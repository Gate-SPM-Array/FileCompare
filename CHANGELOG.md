# Changelog

## v0.1.0

Prima versione, derivata da AdbSync v0.1.8 (log, lingue, filtri di esclusione, verifica a campione).

- Confronto di due cartelle locali o di rete: A (riferimento) e B (da verificare), in sola lettura.
- Modalità superfast: CRC32 dei blocchi iniziale e finale, con dimensione del blocco in base alla dimensione del file (o fissa con `--chunk`).
- Modalità completa: SHA-256 e CRC32 dell'intero file in una sola lettura. Modalità solo metadati.
- Contenuto confrontato anche con dimensione e data uguali; file solo in B evidenziati; `--hash-all` per gli hash dei file non accoppiati.
- Report CSV (tutti i file: dimensioni, date di modifica e creazione, attributi, CRC32, SHA-256) e HTML (esito, parametri, riepilogo, differenze); impronta SHA-256 dei report nel log.
- Cartelle illeggibili, collegamenti non seguiti e nomi duplicati segnalati: il confronto risulta incompleto, mai "nessuna differenza".
- Interfaccia grafica (FileCompare.exe) e riga di comando (filecompare-cli.exe) con codici di uscita; italiano e inglese.
