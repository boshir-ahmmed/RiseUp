# RiseUp desktop checks

Run against a local Development instance with the seeded SQLite accounts. Both browser checks restrict requests to the selected local origin. The workspace check opens the pitch confirmation without sending it.

From the repository root, install the locked browser tools, start RiseUp on a free local port, and run the check in a second terminal.

```sh
npm ci --prefix tools/browser --ignore-scripts
dotnet run --project src/RiseUp.Web.UI --no-launch-profile -- --environment Development --urls http://127.0.0.1:5214
```

```sh
node tools/browser/check-workspace.cjs http://127.0.0.1:5214 --desktop
node tools/browser/check-directories.cjs http://127.0.0.1:5214
```

Set `CHROMIUM_PATH` if Chromium is installed outside `/usr/bin/chromium`. Use a fresh demo with the seeded package, credits, accepting investor and connected conversation. The desktop check covers the one-column feed and sticky header at five widths, account menu, Messages and Alerts, Pitch Studio editor and checklist, funding validation, pre-send review, All tools, conversations and verification. The HTTP and service tests in `tests/` exercise delivery, authorization and persistence.

The directory check needs network seeding enabled for multiple pages of Dhaka results. It checks sidebar access for founders, investors, team members and guests, tests controls at six desktop widths, follows the Recommended and Connected tabs into a conversation, and checks Team, Wallet and location filters.

Use `dotnet test -c Release` with the .NET 10 SDK and Poppler installed. Run the application tests separately from browser checks on resource-constrained hosts. The private evidence renderer has a bounded execution time.

## Funding rehearsal

This check writes fictional bank evidence, confirms one transfer and enables demo listing on **both** profiles. Use a disposable Development SQLite demo with Sadia and Nodi Freight connected, completed business verification and no open case. Stop any other automated test that uses these accounts. The check requires the SQLite login marker and limits browser requests to the local origin.

```sh
node tools/browser/check-funding.cjs http://127.0.0.1:5214 --disposable-demo
```

The three sessions exercise the proposal, independent evidence, Finance assignment and matching, both approvals, visibility, profile pages, dashboards and two printable records. It uses no gateway. Set RISEUP_REHEARSAL_DIR to an existing private directory outside the checkout for screenshots and PDFs. Discard the test database after the rehearsal.
