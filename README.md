# ReceiptFlow

ReceiptFlow is a portfolio project for reviewing Brazilian retail receipts and tracking confirmed spending in BRL. Its central question is simple. **Which line on the receipt supports the amount you are about to record?**

> **D1 · Local workspace.** Sign in as one of two synthetic owners and explore the empty workspace. Receipt intake, extraction, financial operations and cloud deployment are later milestones. Use synthetic documents only.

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

Open [ReceiptFlow](http://127.0.0.1:4400). Choose **Owner A**, navigate to Receipts, sign out and switch to **Owner B**. The second workspace starts at Overview. Reloading clears the in-memory session. A local profile is a demo identity. Anyone with access to this machine can choose either profile.

The launch script checks port 4400, creates fresh local keys and starts the `receiptflow-local` Compose project without pulling images. Only Nginx joins the gateway network and publishes the loopback port. Receipts and Processor run in separate Functions hosts on an internal network. Azurite uses separate accounts for each host and the business store. No Azure credentials or subscription are needed.

```powershell
node scripts/local.mjs check
curl.exe -i http://127.0.0.1:4400/api/local/ready
curl.exe -i http://127.0.0.1:4400/api/local/workspace
npm.cmd test --prefix web
npm.cmd run e2e --prefix web
node scripts/local.mjs down
```

Expect 200 from readiness and 401 from the unsigned workspace request. Readiness requires Processor to reach Receipts, initialize the private container, queue and table in Azurite and be denied owner access. The local routes are for the demo harness only. The proposed `/api/v1` contract has no live receipt operations in D1.

Use `down` before rebuilding or restarting. It stops the project services and retains their dedicated volume. Reuse the published files and cached images with `up` for an offline start. Never publish the development Compose configuration to a hosted runtime. Keep expanded Compose configuration and local secrets out of logs and tickets.

The local bearer sessions expire after 30 minutes. Signing out revokes the current session and switching accounts clears the active view. Closing a page drops the browser's token and attempts revocation. Only the local launcher provides the worker identity. Do not use these identities with real data.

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
