# POC Tracker

A Windows app for HIV and Hepatitis C point of care testing.
It runs on one PC and keeps all data in one encrypted database file.

## Start the app

1. Open the `publish` folder.
2. Double click `POCTracker.exe`.
3. The first time, the app asks you to create the password. Use 8 characters or more.

The `publish` folder is self-contained. You can copy it to another Windows PC and it runs
without installing .NET.

**Write the password down and keep it safe.** The database is encrypted with it.

When you create the account, the app shows a **recovery code** one time. Print it, or save it
as a text file, and keep the paper away from the laptop. The code sets a new password if you
forget it. It does not change the data. Without the password and without the code, the data
cannot be opened.

If you forget the password, choose **Forgot password - use the recovery code** on the sign-in
window. Type the code and a new password.

## Where the data lives

`%LOCALAPPDATA%\POCTracker\`

To keep the data in another folder (a USB drive or a mapped drive), start the app with the
folder path:

```
POCTracker.exe --data "D:\POC Tracker data"
```

- `poc.db` — the encrypted database
- `poc.key` — the key file that works with your password
- `forms\` — the uploaded state forms
- `backups\` — the backups you make in Settings

## Screens

- **Dashboard** — month counts and warnings: expired lots, lots that expire soon, low stock,
  and a backup that is old or missing. It also lists reactive tests that still wait for a
  confirmatory result. Choose a test, then record the result.
- **Patients** — add and edit patients. The patient code is required. Names are optional.
  The **Find a patient** box in the side bar searches from any screen, by code, name or phone.
- **Testing** — record a test. Pick the patient, the test type and the lot. Saving a test
  removes one kit from that lot.
- **Inventory and lots** — receive a kit lot with a lot number and an expiration date.
  Add or remove units with a reason (stock adjust, expired or waste, count correction, damaged).
- **State forms** — upload a blank state form template, and upload completed forms and link
  them to a patient. You can also **make a filled state form** from a stored test. The app
  writes a PDF with the patient and test values. Check it, then sign it.
- **Mileage** — add outreach trips with odometer values or miles. See the month total.
- **Monthly reports** — screening, mileage and kit usage reports. Show on screen, then export
  to PDF or CSV with your organization name and the month on top. Tick **Whole year** for the
  year figures. The screening report shows the positivity rate.
- **Settings and backup** — organization name, state, warning levels, backup reminder, idle
  lock time, password change, users, backup, restore, a backup check, a full data export,
  and the audit log. The audit log has date, user and action filters, older pages, and export
  to PDF or CSV.

## Reports

- **Screening report:** people screened (a person counts once in a month), HIV tests,
  HCV tests, results by test type, reactive results, confirmatory positive and pending,
  and a table by site.
- **Mileage report:** trips with miles, total miles, and miles by site.
- **Kit usage report:** kits used and kits discarded per lot, plus kits on hand now.
- A tick box switches any report to the whole year.

## Data safety

- Make a backup each week in **Settings and backup**. The dashboard warns you when the last
  backup is old.
- **Check a backup** opens a copy of the backup and counts the rows, so you know it works.
- **Export all data (CSV)** writes every table to a folder, so the record can be read without
  the app.
- The screen locks after 10 idle minutes (you can change this in Settings). The lock is
  written to the audit log.
- A user with the **Viewer** role can read every screen, but the add, edit, delete, backup and
  export buttons are disabled. Only an Admin can add users.
- Keep Windows BitLocker on, so a stolen PC does not give access to the files.
- The app sends no data anywhere. There is no cloud and no email.
- If you want cloud backup or sync later, use only a service that signs a business
  associate agreement with you.

## Develop or rebuild

```
dotnet build
dotnet run
dotnet publish -c Release -r win-x64 --self-contained true -o publish
```

Check the data layer without the windows:

```
publish\POCTracker.exe --selftest
```

The result is written to `%TEMP%\poctracker-selftest-last.log`.

Drive the real windows end to end (Windows UI Automation):

```
dotnet build tools/UiCheck
.\tools\UiCheck\bin\Debug\net10.0-windows\UiCheck.exe publish\POCTracker.exe ui-run
```

The run writes its log, screenshots, report files and a backup under `ui-run\`.
The last run passed all 347 checks.

To install the app for the current user with a desktop and Start menu shortcut:

```
powershell -ExecutionPolicy Bypass -File tools\install.ps1
```

## Stack

- .NET 10 WPF (C#)
- SQLite with SQLCipher encryption (`SQLitePCLRaw.bundle_e_sqlcipher`)
- QuestPDF for the PDF reports (Community license)
