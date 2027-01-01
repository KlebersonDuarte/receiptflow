"""Check the published ReceiptFlow API design without starting any services."""

import unittest
from pathlib import Path

import yaml
from jsonschema import Draft202012Validator, FormatChecker
from openapi_spec_validator import validate

CONTRACT = Path(__file__).with_name("openapi.yaml")


class ContractLoader(yaml.SafeLoader):
    """Reject duplicate mapping keys before YAML can silently overwrite them."""

    def construct_mapping(self, node, deep=False):
        mapping = super().construct_mapping(node, deep=deep)
        if len(mapping) != len(node.value):
            raise ValueError(f"Duplicate YAML key near line {node.start_mark.line + 1}")
        return mapping


def check_references(value):
    if isinstance(value, dict):
        for key, item in value.items():
            if key in ("$ref", "$dynamicRef") and not item.startswith("#/"):
                raise ValueError("The API contract must use local references")
            check_references(item)
    elif isinstance(value, list):
        for item in value:
            check_references(item)


class ContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.spec = yaml.load(CONTRACT.read_text(encoding="utf-8-sig"), Loader=ContractLoader)
        check_references(cls.spec)
        cls.schemas = cls.spec["components"]["schemas"]

    def validator(self, name):
        root = {"$ref": f"#/components/schemas/{name}", "components": self.spec["components"]}
        return Draft202012Validator(root, format_checker=FormatChecker())

    def test_openapi_document(self):
        validate(self.spec)
        self.assertEqual(self.spec["servers"], [{"url": "/api/v1"}])

    def test_ambiguous_or_remote_inputs_are_rejected(self):
        with self.assertRaises(ValueError):
            yaml.load("state: queued\nstate: confirmed", Loader=ContractLoader)
        with self.assertRaises(ValueError):
            check_references([{"$ref": "other.yaml#/Thing"}])

    def test_caller_separation(self):
        counts = {"OwnerBearer": 0, "ProcessorBearer": 0}
        for path, methods in self.spec["paths"].items():
            role = "ProcessorBearer" if path.startswith("/internal/") else "OwnerBearer"
            for method, operation in methods.items():
                if method not in {"get", "post", "put", "patch", "delete", "head", "options", "trace"}:
                    continue
                with self.subTest(path=path, method=method):
                    self.assertEqual(operation["security"], [{role: []}])
                    self.assertIn("401", operation["responses"])
                    self.assertIn("403", operation["responses"])
                    counts[role] += 1
        self.assertEqual(counts, {"OwnerBearer": 13, "ProcessorBearer": 7})

    def test_schemas_and_examples(self):
        examples = 0
        for name, schema in self.schemas.items():
            with self.subTest(schema=name):
                Draft202012Validator.check_schema(schema)
                for example in schema.get("examples", []):
                    self.validator(name).validate(example)
                    examples += 1
        self.assertGreaterEqual(examples, 12)

    def test_invalid_confirmation(self):
        confirmation = self.schemas["Confirmation"]["examples"][0]
        for change in (
            {"amountCents": 28.90},
            {"amountCents": "0"},
            {"amountCents": "02890"},
            {"amountCents": "-1"},
            {"reviewVersion": 2},
            {"ownerId": "other"},
        ):
            with self.subTest(change=change):
                self.assertFalse(self.validator("Confirmation").is_valid(confirmation | change))

    def test_synthetic_amounts(self):
        purchase = self.schemas["SaveDraft"]["examples"][0]["purchase"]
        amount = int(purchase["amountCents"])
        lines = sum(int(line["netCents"]) for line in purchase["lines"])
        discount = int(purchase["adjustments"][0]["amountCents"])
        payment = sum(map(int, purchase["paymentsCents"])) - int(purchase["changeCents"])
        self.assertEqual(amount, 2890)
        self.assertEqual(lines - discount, amount)
        self.assertEqual(payment, amount)
        summary = self.schemas["Summary"]["examples"][0]
        self.assertEqual(summary["amountCents"], "4000")
        for grouping in ("byCategory", "byDay"):
            rows = summary[grouping]
            self.assertEqual(sum(int(row["amountCents"]) for row in rows), 4000)
            self.assertEqual(sum(row["count"] for row in rows), summary["count"])


if __name__ == "__main__":
    unittest.main()
