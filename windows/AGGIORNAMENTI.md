# Aggiornamenti FILIDESK con Velopack e GitHub Releases

## Compatibilità

FILIDESK è un'app WinForms .NET Framework compilata con riferimenti DLL diretti.
Velopack 1.2.0 fornisce una build `net472`, quindi viene integrato senza cambiare
tecnologia e senza modificare le funzioni esistenti.

## Prima installazione

Gli aggiornamenti automatici funzionano solo per la copia installata tramite
`FILIDESK-Setup.exe` generato da Velopack. La vecchia copia ZIP/portable non può
aggiornarsi da sola: va sostituita una sola volta con l'installer Velopack.

## Pubblicare una nuova versione

1. Modifica il codice.
2. Aggiorna la versione in `AssemblyInfo.cs` e `app.rc`.
3. Fai commit e push sul repository GitHub.
4. Crea e pusha un tag semantico, per esempio:

   ```powershell
   git tag v1.7.1
   git push origin v1.7.1
   ```

5. GitHub Actions compila FILIDESK, crea il pacchetto Velopack e pubblica la
   GitHub Release con installer, pacchetti full/delta e feed di aggiornamento.

Il workflow imposta automaticamente nell'app l'URL del repository in cui viene
eseguito. Per build manuali, imposta lo stesso URL in `UpdateConfig.cs` oppure usa
`build-release.ps1 -Version 1.7.1 -RepoUrl https://github.com/OWNER/REPO`.

## Comportamento nell'app

All'avvio FILIDESK controlla GitHub Releases:

- se c'è una nuova versione, mostra “Nuova versione X.Y.Z” e il pulsante
  **Aggiorna ora**;
- premendo il pulsante scarica l'aggiornamento, lo installa e riavvia l'app;
- se non c'è nessun aggiornamento, mostra “FILIDESK è aggiornata.”;
- errori di rete o di aggiornamento vengono scritti in `FILIDESK.log`.

Il repository deve essere pubblico, oppure serve un token GitHub per leggere le
release private. Non incorporare mai un token personale nell'app distribuita.
