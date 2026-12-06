# FileCompare v0.1.0

[English](README.md) · **Italiano**

Confronto di due cartelle per le attività di **ripristino dopo una compromissione cyber**: verifica che quanto ripristinato (B) coincida con il riferimento (A, es. un backup pulito) e produce un **report** con dimensione, date e checksum di ogni file.

**Legge soltanto: non modifica, non copia e non cancella mai nulla.**

Deriva da [AdbSync](https://github.com/Gate-SPM-Array/AdbSync), di cui riprende log, report, lingue e la verifica a campione; AdbSync resta dedicato alla copia dal telefono.

## Modalità di confronto

| Modalità | Cosa legge | Quando usarla |
|---|---|---|
| **Superfast** (`fast`, predefinita) | CRC32 dei **primi e ultimi N byte** di ogni file, con N in base alla dimensione | primo controllo rapido di grandi volumi |
| **Completa** (`full`) | **SHA-256 e CRC32 dell'intero file** | verifica da allegare come evidenza |
| **Solo metadati** (`meta`) | nessun contenuto: dimensione e data | inventario veloce, **non è una verifica** |

Blocchi della modalità superfast (letti sia all'inizio sia alla fine del file):

| Dimensione del file | Blocco |
|---|---|
| fino a 1 MB | tutto il file |
| fino a 100 MB | 64 KB |
| fino a 1 GB | 256 KB |
| fino a 10 GB | 1 MB |
| oltre 10 GB | 4 MB |

Con `--chunk` si impone un blocco fisso.

> ⚠️ La superfast **non vede una modifica solo nella parte centrale** del file (es. un binario patchato a metà). Va bene come filtro iniziale; per dichiarare un file integro usare la modalità completa.

Il contenuto viene confrontato **anche quando dimensione e data coincidono**: chi altera un file può rimettere la data originale.

## Esiti

| Esito | Codice CSV | Significato |
|---|---|---|
| Solo in A (manca in B) | `ONLY_A` | file non ripristinato |
| Solo in B (in più) | `ONLY_B` | file comparso rispetto al riferimento: **da esaminare** |
| Dimensione diversa | `SIZE_DIFF` | |
| Contenuto DIVERSO | `CONTENT_DIFF` | stessa dimensione, hash diversi |
| Non leggibile | `UNREADABLE` | file o cartella non leggibile: **non verificato** |
| Data diversa (contenuto non letto) | `DATE_DIFF` | solo modalità meta |
| Contenuto uguale, data diversa | `SAME_CONTENT_DATE_DIFF` | |
| Dimensione e data uguali (contenuto non letto) | `META_EQUAL` | solo modalità meta |
| Identico | `IDENTICAL` | dimensione, data (entro la tolleranza) e hash uguali |
| Escluso | `EXCLUDED` | corrisponde a una regola di esclusione |

L'esito "nessuna differenza" compare solo se il confronto è **completo** (nessuna cartella illeggibile, non annullato) e il contenuto è stato letto.

## Log e report

Ogni confronto crea una cartella `logs\<data_ora>_<A>_vs_<B>\` con:

- `sessione.log`: parametri, utente e computer, problemi di scansione, differenze, esito, e l'**impronta SHA-256 dei report** prodotti (catena di custodia);
- `report_<data_ora>.csv`: **tutti i file**, separatore `;`, UTF-8 (si apre in Excel). Colonne:
  `percorso; esito; esito_codice; dimensione_A; dimensione_B; modificato_A; modificato_B; creato_A; creato_B; attributi_A; attributi_B; crc32_A; crc32_B; sha256_A; sha256_B; metodo; blocco_byte; note`
  (date ISO 8601 con fuso orario);
- `report_<data_ora>.html`: esito, parametri, riepilogo per esito e tabella delle differenze (`--html-all` per tutti i file).

`logs\SystemLOG\system_<anno-mese>.log` raccoglie avvii ed errori imprevisti.

## Uso

**Interfaccia grafica**: avvia `FileCompare.exe`, scegli le cartelle A e B, la modalità, premi **🔍 Confronta**. L'elenco si filtra per esito; il doppio clic mostra il file in Esplora risorse.

**Riga di comando**:

```
filecompare-cli D:\Backup\Server01 \\server01\c$\inetpub --mode full --hash-all
filecompare-cli E:\Ref F:\Restore --mode fast --exclude "*.log" --exclude "Temp/"
```

Opzioni principali: `--mode meta|fast|full`, `--chunk 64K`, `--hash-all` (hash anche dei file da una parte sola: utile per gli IOC dei file comparsi in B), `--tolerance <s>` (predefinita 2, per FAT/exFAT), `--exclude`, `--threads`, `--log-dir`, `--html-all`, `--list`, `--lang en`. `filecompare-cli --help` per l'elenco completo.

Codici di uscita: `0` nessuna differenza, `1` differenze, `2` confronto incompleto o annullato, `3` errore di utilizzo.

## Installazione

Estrai lo zip in una cartella (programma portable: `data\` e `logs\` accanto all'eseguibile; se la cartella non è scrivibile si usa `%LOCALAPPDATA%\FileCompare`). Richiede il **.NET 10 Desktop Runtime x64**: https://dotnet.microsoft.com/download/dotnet/10.0

Note per l'uso forense:
- i file sono aperti in sola lettura e condivisi; la lettura può aggiornare la *data di ultimo accesso* se Windows la registra (`fsutil behavior query disablelastaccess`). Per un'acquisizione forense lavora su una copia o un'immagine montata in sola lettura;
- i file nascosti e di sistema sono inclusi; junction e collegamenti simbolici a cartelle **non** vengono seguiti e sono segnalati nel log;
- i percorsi sono confrontati senza distinzione tra maiuscole e minuscole (come NTFS).

## Compilazione

```
dotnet build -c Release
dotnet test -c Release
dotnet publish src/FileCompare.Gui -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=none
dotnet publish src/FileCompare.Cli -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=none
```

## Traduzioni

Come in AdbSync: il testo italiano nel codice è la chiave, `lang\en.json` contiene l'inglese. Per un'altra lingua copia `en.json` in `lang\<codice>.json` e traduci i valori lasciando invariati i segnaposto `{0}`, `{1}`…

## Licenza

MIT
