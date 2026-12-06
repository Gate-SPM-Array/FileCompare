# FileCompare v0.1.0

**English** · [Italiano](README.it.md)

Two-folder comparison for **recovery after a cyber compromise**: it checks that what was restored (B) matches the reference (A, e.g. a clean backup) and produces a **report** with size, dates and checksums of every file.

**Read-only: it never modifies, copies or deletes anything.**

Derived from [AdbSync](https://github.com/Gate-SPM-Array/AdbSync) (logs, reports, languages, sample verification); AdbSync stays dedicated to copying from phones.

## Comparison modes

| Mode | What it reads | When to use it |
|---|---|---|
| **Superfast** (`fast`, default) | CRC32 of the **first and last N bytes** of each file, N based on size | quick first pass on large volumes |
| **Full** (`full`) | **SHA-256 and CRC32 of the whole file** | verification to attach as evidence |
| **Metadata only** (`meta`) | no content: size and date | quick inventory, **not a verification** |

Superfast blocks (read at both the start and the end of the file): up to 1 MB the whole file; up to 100 MB 64 KB; up to 1 GB 256 KB; up to 10 GB 1 MB; above 4 MB. `--chunk` forces a fixed block.

> ⚠️ Superfast **does not see a change only in the middle** of a file. Use it as a first filter; to declare a file intact use full mode.

Content is compared **even when size and date match**: an attacker can restore the original timestamp.

## Results

`ONLY_A` only in A (not restored) · `ONLY_B` only in B (**to examine**) · `SIZE_DIFF` · `CONTENT_DIFF` · `UNREADABLE` (not verified) · `DATE_DIFF` (meta mode) · `SAME_CONTENT_DATE_DIFF` · `META_EQUAL` (meta mode) · `IDENTICAL` · `EXCLUDED`.

"No differences" is reported only when the comparison is **complete** (no unreadable folders, not cancelled) and the content was read.

## Logs and reports

Each comparison creates `logs\<date_time>_<A>_vs_<B>\` with `sessione.log` (parameters, user and computer, scan problems, differences, result and the **SHA-256 of the reports**), `report_<date_time>.csv` (**every file**, `;`-separated UTF-8, columns `percorso; esito; esito_codice; dimensione_A; dimensione_B; modificato_A; modificato_B; creato_A; creato_B; attributi_A; attributi_B; crc32_A; crc32_B; sha256_A; sha256_B; metodo; blocco_byte; note`, ISO 8601 dates) and `report_<date_time>.html` (result, parameters, summary, differences; `--html-all` for every file).

## Usage

GUI: run `FileCompare.exe`, pick folders A and B and the mode, press **🔍 Compare**.

Command line:

```
filecompare-cli D:\Backup\Server01 \\server01\c$\inetpub --mode full --hash-all
filecompare-cli E:\Ref F:\Restore --mode fast --exclude "*.log" --exclude "Temp/"
```

Exit codes: `0` no differences, `1` differences, `2` incomplete or cancelled, `3` usage error. See `filecompare-cli --help`.

## Installation

Unzip anywhere (portable: `data\` and `logs\` next to the exe, or `%LOCALAPPDATA%\FileCompare` if not writable). Requires the **.NET 10 Desktop Runtime x64**: https://dotnet.microsoft.com/download/dotnet/10.0

Reading may update the *last access time* if Windows records it; for forensic acquisition work on a copy or a read-only mounted image. Hidden and system files are included; folder junctions and symlinks are not followed and are logged.

## Build

```
dotnet build -c Release
dotnet test -c Release
dotnet publish src/FileCompare.Gui -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=none
dotnet publish src/FileCompare.Cli -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=none
```

## License

MIT
