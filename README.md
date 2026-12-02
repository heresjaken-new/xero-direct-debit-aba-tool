# Xero Direct Debit ABA Tool

Made by Jake Gardner of [Baseline Partners](https://baselinepartners.com.au/) and released free for anyone to use, under the [MIT Licence](LICENSE).

A small Windows desktop app for Australian businesses that collect payments by direct debit and keep their invoices in **Xero**.

Xero can't create direct debit bank files, and its reports can't include contacts' bank details. This tool fills the gap:

1. **Stores your direct debit clients** (account title, BSB, account number, DDR details) in an encrypted file.
2. **Imports a Xero export.** Use a saved *Aged Receivables Detail* report exported to CSV or Excel.
3. **Matches the invoices to your clients** so you can review and untick lines.
4. **Creates a BECS direct entry (ABA) file** to upload to your bank, plus a summary and a CSV for recording the batch deposit in Xero.

It runs entirely on your PC. Your data is never sent anywhere. The only network request is an optional check for new versions (see [Updates](#updates)).

## Getting started

1. Put `DirectDebitTool.exe` in a folder of its own, e.g. `Documents\Direct Debit Tool`. Everything the app saves goes in that folder, so you can move or sync the whole folder (e.g. with OneDrive).
2. Run it. Read and accept the disclaimer, then enter your business's direct entry details from your bank's approval: bank code, user name, APCA user ID, remitter name, and your BSB/account. These are saved in `settings.json`.
3. Choose a passphrase for the client store. **If you lose it, the stored bank details can't be recovered.**
4. Add your clients on the **Clients** tab. The *Xero contact name* must match the contact in Xero exactly. You can also add other names, or match them from the run screen later.

## Each run

1. In Xero, open your saved Aged Receivables Detail report. **New run → Open report in Xero** takes you straight there once you've pasted the report's address into *Settings → Xero report link*.
2. **Filter the report so it only shows the invoices you want to direct debit**, for example only your direct debit contacts, or invoices with the reference `Direct Debit`. Include the *Invoice Number*, *Invoice Reference*, *Due Date* and *Total* columns, then export it as CSV or Excel.
3. **New run → Import Xero report…**. Invoices with the direct debit reference (default `Direct Debit`) and the chosen due date are listed. *Debit on* defaults to the next business day; you can switch it to the due date or a custom date.
4. Check the lines. Lines are blocked if the client is unknown, has no DDR, is suspended or has incomplete bank details. Invoices already in an earlier run are flagged and unticked.
5. **Generate ABA file**. A folder such as `ABA Files\2026-12-15 run 1\` is created with:
   - `DD_20261215_run1.aba`: upload this to your bank's direct entry / direct debit service.
   - `…_summary.txt`: count, total and invoice list. Check it against what the bank shows.
   - `…_xero_batch_deposit.csv`: the invoices to include in the Xero batch deposit once the debits clear.
6. If a file is never processed, **void** the run on the *Run history* tab so its invoices can be debited again without a warning.

## Files in the app folder

| File | Contents |
|---|---|
| `settings.json` | Your business/bank settings (plain text) |
| `Data\vault.dat` | Clients and run history, encrypted (AES-256-GCM, key from your passphrase via PBKDF2-SHA256) |
| `Data\vault.dat.bak1–5` | Automatic backups of the previous five saves |
| `Data\vault.lock` | Shows which PC has the store open, so you're warned before editing on two PCs at once |
| `ABA Files\` | Generated runs. **The .aba files contain full account numbers in plain text** because the bank needs them. |

## Updates

When the app opens (and about once a day while it stays open), it asks GitHub whether a newer version has been released here. If so, a banner offers a link to the download page. Nothing is downloaded or installed automatically, and no information about you or your data is sent. Turn it off in *Settings → Updates*.

To update, close the app and replace `DirectDebitTool.exe` with the new one. Your settings, clients and run history live beside the exe (`settings.json`, `Data\`, `ABA Files\`), so they carry over.

## ABA format

These are fixed-width 120-character records with CRLF line endings:

- a type 0 header
- one type 1 detail record per debit (transaction code 13, lodgement reference = invoice number)
- a type 7 file total record

Text fields are upper-cased and limited to the BECS character set. A *Balanced* mode (Settings) adds an offsetting code 50 credit to your own account for banks that require it.

Always check the totals in your bank's portal before confirming a file.

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows.

```powershell
dotnet test                      # run the tests
.\build.ps1                      # tests + publish to .\publish\DirectDebitTool.exe
.\build.ps1 -OutputDir C:\Tools\DirectDebit
```

Release builds are self-contained, single-file and **trimmed**: unused parts of .NET are removed, so the exe is about 23 MB instead of 47 MB. The app's own code, ExcelDataReader and all of WinForms are kept whole (see `DirectDebitTool.App.csproj`). If you add a feature that relies on reflection, test the published exe as well as `dotnet run`.

### Releasing a new version

1. Bump `<Version>` in `Directory.Build.props` (e.g. `1.1.0`).
2. Run `.\build.ps1`.
3. Create a GitHub release tagged `v1.1.0` and attach `publish\DirectDebitTool.exe`. Installed copies will show the update banner.

The repository that copies check is set in `AppInfo.GitHubRepo` (`DirectDebitTool.App/AppInfo.cs`). Forks should change it to their own repository.

`DirectDebitTool.Tests/private/` is gitignored. It can hold real, bank-accepted .aba files and a `fixture.json` for byte-for-byte regression tests (see `PrivateFixtureTests.cs`). Those tests are skipped when the folder is absent.

## Licence and disclaimer

Released under the [MIT Licence](LICENSE): you're free to download, use, copy and change it.

**Use at your own risk.** The software is provided "as is", without warranty of any kind. To the extent permitted by law, Jake Gardner and Baseline Partners take no responsibility for your data, the security of this product, or any loss arising from its use, including incorrect, duplicated, missed or failed debits. You're responsible for checking every file before submitting it to your bank, keeping your clients' bank details and Direct Debit Requests secure, and meeting your bank's direct entry terms and BECS obligations.

Not affiliated with or endorsed by Xero Limited or any bank.
