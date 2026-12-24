# SQLST

### ⬇ [Download SQLST 0.37.1 for Windows (installer, .exe)](https://github.com/ErolCanDemir/SQLST/releases/download/v0.37.1/SQLST-Kurulum-0.37.1.exe) · [User guide (PDF)](https://github.com/ErolCanDemir/SQLST/releases/download/v0.37.1/SQLST-Kullanim-Kilavuzu-0.37.1.pdf) · [All releases](https://github.com/ErolCanDemir/SQLST/releases)

**SQLST** is a lightweight, fast and safety-first database query and management tool for Windows that works with
**SQL Server, PostgreSQL, MySQL/MariaDB, Oracle and MongoDB** from a single interface. It is built for the
environments where SQL Server Management Studio cannot be installed or feels too heavy: it installs per user without
administrator rights and covers the everyday work — running queries in tabs with schema-aware autocomplete, exploring
and scripting database objects, editing table data, reading execution plans and exporting results to Excel, CSV and
JSON — while adding guard rails and power tools of its own: a **Safe Write** mode that runs data-changing statements
inside a transaction so you can preview the effect before committing, raw values shown exactly as the database
stores them, a live **SQL Profiler** on Extended Events with query-signature grouping and a visual deadlock graph,
a **Full-Text Search** assistant and index wizard, a **Record Map** that walks foreign keys from any row to all of
its related records, schema and data comparison with sync scripts, a **Table Designer** that turns column edits into
a reviewed ALTER script applied in one transaction, a visual query designer, a LINQ ⇄ SQL
translator, log-table analysis, built-in REST and SOAP clients, and an optional local AI assistant that runs fully
offline so your data never leaves the machine.

## ⬇ Download

Get the latest installer from **[Releases](https://github.com/ErolCanDemir/SQLST/releases/latest)** —
`SQLST-Kurulum-x.y.z.exe` — and run it. No administrator rights are required. The user guide
(**SQLST-Kullanim-Kilavuzu-x.y.z.pdf**, in Turkish) is attached to the same release and is also in [`docs/`](docs/).

**Requirements:** Windows 10/11 (64-bit). The installer is self-contained; no separate .NET installation is needed.

### 🏠 With the local AI assistant

Prefer **[SQLST-AI-Kurulum-0.36.0.exe](https://github.com/ErolCanDemir/SQLST/releases/download/v0.36.0/SQLST-AI-Kurulum-0.36.0.exe)**
(~1.6 GB) if you also want the offline AI assistant. It installs SQLST together with [Ollama](https://ollama.com) and,
during setup, downloads the **Qwen2.5-Coder 7B** model (~4.7 GB, Apache-2.0) from the official Ollama library — so an
internet connection is needed once. After that the assistant runs fully on your machine; no API key, nothing leaves
the computer. If the download is blocked, SQLST still installs and the AI tab shows what is missing.
The AI installer was not rebuilt for 0.37.1 — after installing it, run **[SQLST-Kurulum-0.37.1.exe](https://github.com/ErolCanDemir/SQLST/releases/download/v0.37.1/SQLST-Kurulum-0.37.1.exe)** to update the app to 0.37.1.

> The user interface and the user guide are in **Turkish**.

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows.

```
dotnet build SQLST.slnx
dotnet test SQLST.slnx
```

The application project is `src/SQLST.App` (.NET 10 + WPF, plain ADO.NET — no ORM). The installer is produced by
`installer/derle.ps1` (Inno Setup 6). Some tests connect to a local SQL Server LocalDB instance.

## License

Copyright © 2026 Erolcan Demir. **All rights reserved.** The source code is published for viewing only — see
[LICENSE](LICENSE). You may download and use the released installer; copying, modifying, redistributing or
publishing your own builds or releases of this software is not permitted without written permission.
