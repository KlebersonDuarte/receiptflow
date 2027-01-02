# Synthetic holdout v1

The 60 ground-truth records in [labels.json](labels.json) predate extraction code. Price and amount fields use BRL cents. Each item is a zero-based catalog index followed by the quantity. A discount is a receipt-level magnitude. All examples are fictitious. The printed footer identifies test data without fiscal value.

| Group | Files | Input |
| --- | --- | --- |
| digital | 01–20 | One-page digital PDFs with embedded text |
| clear | 21–40 | Clean grayscale PNGs |
| difficult | 41–60 | JPEGs with rotation, blur and compression |

Reserve all four layouts for evaluation. Do not use the images, labels, merchant list or templates to develop extraction rules. Develop on independent fixtures outside this directory. Keep malformed inputs and replay tests outside the accuracy denominator. Only document bytes may reach the extractor.

On the Windows reference platform, run `python evaluation/render.py` after installing the [evaluation dependencies](requirements.txt). Outputs and their digest manifest live under ignored `artifacts/evaluation`. The tracked [manifest](manifest.json) records the initial reference hashes. Keep the reference artifacts for scoring. The command refuses a hash mismatch on every platform. Never regenerate expected values after tuning.

Run `python -m pytest evaluation -q` on Windows or Linux. Both runners check the same label hash, arithmetic, PDF totals and merchants, image decoding and two independent renders on that runner. Windows additionally verifies all 60 original byte digests and detects a damaged copy. Linux produced different file bytes with the same labels. Use only the verified Windows artifacts for OCR comparisons.

At evaluation, score unedited results using independent IDs. Report exact counts and misses by group, template and engine. Include exact merchant, date and amount matches, item precision and recall, latency, failures, review rate and pages consumed. Target at least 38 exact amounts in the 40 clear cases. Report the 20 difficult cases separately. Fixture generation is not an OCR benchmark.
