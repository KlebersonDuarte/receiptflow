# ReceiptFlow

ReceiptFlow is a portfolio project for reviewing Brazilian retail receipts and tracking confirmed spending in BRL. Its central question is simple. **Which line on the receipt supports the amount you are about to record?**

> **D2 · Durable intake.** Upload a synthetic JPEG, PNG or PDF, track it in Receipts and review the effect of deletion. Extraction, source viewing, purchase confirmation and cloud deployment are later milestones. Use synthetic documents only.

## Run the local workspace

Use Docker Desktop with Linux containers and Compose, the .NET 10 SDK, Node.js 24 with npm, Python 3.14 and Chrome. Start Docker first. Run these commands in PowerShell from the repository root. Preparation needs network access to download tools and packages.

```powershell
node scripts/local.mjs pull
dotnet test ReceiptFlow.slnx -c Release
dotnet publish services/Receipts -c Release --no-restore -o artifacts/Receipts -p:UseAppHost=false
dotnet publish services/Processor -c Release --no-restore -o artifacts/Processor -p:UseAppHost=false
npm.cmd ci --prefix web
npm.cmd run build --prefix web
node scripts/local.mjs up
```

Open [ReceiptFlow](http://127.0.0.1:4400). Choose **Owner A** and **Add receipt**. Select a synthetic sample, check its name and size, then upload it. Refresh, sign back in and open **Receipts**. Uploading identical bytes reuses the reference. Owner B gets an independent reference. Reloading clears the in-memory session. Anyone with access to this machine can choose either demo profile.

Generate three independent development samples in `artifacts/demo` with the Python environment described below. Keep the evaluation holdout separate.

```powershell
.\.venv\Scripts\python.exe scripts/demo-receipt.py
```

The launch script checks port 4400, creates fresh local keys and starts the `receiptflow-local` Compose project without pulling images. Only Nginx joins the gateway network and publishes the loopback port. Receipts and Processor run in separate Functions hosts on an internal network. Azurite uses separate accounts for each host and the business store. No Azure credentials or subscription are needed.

```powershell
node scripts/local.mjs check
curl.exe -i http://127.0.0.1:4400/api/local/ready
curl.exe -i http://127.0.0.1:4400/api/local/workspace
npm.cmd test --prefix web
npm.cmd run e2e --prefix web
node scripts/local.mjs down
```

Expect 200 from readiness and 401 from the unsigned workspace request. Readiness checks Processor access to Receipts, initialization of private storage and denial of owner access to Processor. The local routes are for the demo harness only. Readiness does not exercise the parser.

Use `down` before rebuilding or restarting. It stops the project services and retains their dedicated volume. Reuse the published files and cached images with `up` for an offline start. Never publish the development Compose configuration to a hosted runtime. Keep expanded Compose configuration and local secrets out of logs and tickets.

The local bearer sessions expire after 30 minutes. Signing out revokes the current session and switching accounts clears the active view. Closing a page drops the browser's token and attempts revocation. Only the local launcher provides the worker identity. Do not use these identities with real data.

## Verify durable intake

Run these checks with the stack running. The recovery test launches and removes a disposable Azurite instance with a test clock. The parser test takes at least 30 seconds. Playwright temporarily pauses the local Processor and resumes it during the tracking test.

```powershell
node scripts/test-recovery.mjs
Get-Content -Raw scripts/check-parser.py | docker exec -i receiptflow-local-validator-1 python -B -
npm.cmd run e2e --prefix web
```

For manual checks, use the generated sample and a demo session. Repeat the upload to compare HTTP 202 and 200. Use the returned receipt ID with GET. DELETE requires the current strong ETag from that GET.

```powershell
$api = 'http://127.0.0.1:4400/api'
$session = curl.exe -fsS -X POST -H 'X-ReceiptFlow-Local: 1' "$api/local/session/A" | ConvertFrom-Json
$auth = "Authorization: Bearer $($session.token)"
curl.exe -i -H $auth -H 'Content-Type: image/png' --data-binary '@artifacts/demo/sample.png' "$api/v1/receipts"
curl.exe -i -H $auth -H 'Content-Type: application/json' --data '{}' "$api/v1/receipts/search"
```

### Runtime boundaries

- Receipts stages up to 4,000,000 bytes privately. A single owner-partition transaction commits a receipt, exact-file marker, job, wake, 24-hour expiry and revision guard. Deletion revokes reads immediately. A 15-second sweep reclaims staged or retired objects and redispatches unclaimed work after 30 seconds.
- Processor reads a dedicated queue. A claim lasts 45 seconds with renewals every 15 seconds. At most five attempts are admitted. Stale claims cannot read or complete work. Processor has no business store credentials.
- A non-root validator runs without networking, cloud credentials or a writable root filesystem. A Unix socket carries private input and a bounded result code. Each document gets a separate process with a 30-second timeout and a 512 MiB address-space limit under a 512 MiB container cap. Linux cgroup v2 memory and swap controls are required. Missing isolation blocks validation. PDF pages render at 144 dpi with a two-page and 25-million-pixel per-page limit. Encrypted PDFs, actions and links are rejected.
- The local validation handoff reports `needsReview` with job code `validated`. The UI shows **File validated**. There are no extracted fields, original downloads, postings or OCR calls yet. All records are undated. Leave **Include undated** checked to see them with a date range. A changed snapshot invalidates pagination. History refreshes every two seconds while visible.

## Prepare the evaluation documents

Use the same project environment as the contract checks below. Keep the [holdout](evaluation/README.md) separate from development samples. Windows is the reference renderer. On other platforms run the portable pytest checks and skip the reference render command.

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install --only-binary=:all: -r evaluation/requirements.txt -r contracts/requirements.txt
.\.venv\Scripts\python.exe evaluation/render.py
.\.venv\Scripts\python.exe -m pytest evaluation -q
```

## Planned journey from paper to report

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
