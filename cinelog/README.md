# CineLog — aggiornamenti

File di aggiornamento automatico dell'app Android CineLog.
`version.json` viene letto dall'app all'apertura: se `versionCode` è maggiore
di quello installato, CineLog mostra il popup "Nuova versione disponibile" e
scarica e installa l'aggiornamento da sola.
`CineLog.apk.b64` è l'APK firmata codificata in base64.
