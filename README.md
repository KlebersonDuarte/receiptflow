# ReceiptFlow

ReceiptFlow is a portfolio project for reviewing Brazilian retail receipts and tracking confirmed spending in BRL. Its central question is simple. **Which line on the receipt supports the amount you are about to record?**

> **Project status · Repository setup.** The product and API design are approved. Application code, OCR benchmarks and deployments are still pending. Use synthetic documents only.

## A purchase from paper to report

A synthetic receipt lists coffee for R$ 18,90 and rice for R$ 12,00, with a R$ 2,00 discount. It also shows R$ 50,00 in cash and R$ 21,10 in change. Both calculations give **R$ 28,90**.

1. Submit a JPEG, PNG or PDF and follow its processing status.
2. Inspect the proposed total alongside the original line. Correct uncertain fields and resolve discrepancies.
3. Confirm the purchase. Repeating that confirmation must add zero to spending.
4. Open the January report. With another R$ 11,10 already recorded, the chart, table and CSV must agree on **R$ 40,00**.

An identical upload reuses the same retained receipt for its owner. A second photograph of the same purchase prompts a review. Two genuine purchases can share the same merchant, date and amount.

## Validate the API contract

Read the [OpenAPI specification](contracts/openapi.yaml) and [request and replay rules](contracts/API%20Contracts.md). The current checks cover the document, owner and processor boundaries, synthetic examples and rejected payloads. They run without a server.

From the repository root in PowerShell with Python 3.14, run

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install --only-binary=:all: -r contracts/requirements.txt
.\.venv\Scripts\python.exe -m pip check
.\.venv\Scripts\python.exe -m unittest discover -s contracts -v
```

On Linux and macOS, use `.venv/bin/python` after creating the environment. [GitHub Actions](.github/workflows/contract.yml) runs the same checks on pull requests and pushes to main.

## Planned architecture

| Component | Responsibility |
| --- | --- |
| Vue 3, TypeScript, PDF.js and ECharts | Review evidence, manage category rules and explore spending. |
| Receipts · C# and .NET 10 isolated Azure Functions | Authorize owners, manage durable state and confirm purchases. |
| Processor · separate Functions host | Validate documents and extract candidates using embedded text or Portuguese Tesseract. |
| Azurite | Provide local Blob, Queue and Table Storage for integration tests. |
| Python and pytest | Evaluate extraction against independently labeled synthetic fixtures. |

The local MVP is designed to run without Azure credentials after prerequisites are installed. A live Azure demonstration is a separate milestone.

## Delivery milestones

- **Intake** — recover an accepted upload after a restart and avoid duplicate work.
- **Review** — connect each field to its source, reconcile totals and save corrections.
- **Reporting** — post exactly once and reconcile the entire filtered CSV with the dashboard.
- **Verification** — test recovery, privacy, accessibility, extraction quality and latency.

Keep real receipts, personal identifiers, cloud credentials, local databases and generated evidence out of this repository.
