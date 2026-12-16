# FILIDESK

**Connessione remota via codice, semplice e veloce.**

FILIDESK è un'app Windows per collegarsi a un altro computer con un codice di 9 cifre: niente account, niente menu inutili. Apri l'app, condividi il tuo codice oppure inserisci quello dell'altro PC, l'host accetta e la sessione parte.

![Schermata principale di FILIDESK](docs/images/home.png)

## Scarica

- **[Setup per Windows](https://github.com/fill545/FILIDESK/releases/latest/download/FILIDESK-win-Setup.exe)** — installazione consigliata, crea il collegamento sul Desktop e nel menu Start.
- **[Versione portable ZIP](https://github.com/fill545/FILIDESK/releases/latest/download/FILIDESK-win-Portable.zip)** — si estrae in una cartella e si avvia `FILIDESK.exe`, senza installazione.
- Tutte le versioni: [GitHub Releases](https://github.com/fill545/FILIDESK/releases)

Gli aggiornamenti arrivano da soli: all'avvio FILIDESK controlla le Release e, se c'è una nuova versione, mostra un popup con **Aggiorna ora**. Download, installazione e riavvio sono automatici.

## Come funziona

1. Apri FILIDESK su entrambi i computer.
2. Chi ospita comunica il proprio codice, mostrato a sinistra e stabile sullo stesso PC.
3. Chi si collega inserisce il codice a destra e preme **CONNETTI**.
4. L'host accetta con la spunta verde e sceglie lo schermo da condividere.
5. La sessione parte: schermo, mouse, tastiera, controller e audio.

![Richiesta di connessione sull'host](docs/images/host.png)

Sull'host, la pagina di richiesta mostra se tastiera+mouse e controller dell'ospite sono presenti, con interruttori per consentire o bloccare ciascun input in qualsiasi momento. La X rossa rifiuta, la spunta verde accetta.

![Sessione remota](docs/images/guest.png)

Chi si collega vede lo schermo ricevuto con statistiche in tempo reale (risoluzione, fps, Mbps) e pallini live che indicano se input e controller sono davvero collegati e funzionanti.

## Caratteristiche

- **Codice stabile di 9 cifre**, legato al computer host: non cambia a ogni avvio.
- **Video fino a 1920×1080 a 60 Hz**, con limite massimo di **40 Mbps** e priorità alla fluidità.
- **Mouse e tastiera remoti**, con conferma in tempo reale che l'input arriva all'host.
- **Controller remoto**: il pad dell'ospite viene trasmesso all'host (per farlo vedere a Windows e ai giochi come controller Xbox virtuale serve il driver ViGEmBus, una tantum).
- **Audio di sistema con Discord escluso**: gioco e programmi si sentono, voci e suoni di Discord no, così niente eco in chiamata.
- **Aggiornamenti automatici** tramite Velopack e GitHub Releases, con popup in stile app.
- **Design pulito e coerente** su ogni schermata, con microanimazioni fluide e pallini di stato live.
- **Leggera**: eseguibile Windows nativo con WebView2 di sistema, niente Electron.

## Requisiti

- Windows 10 build 20348 o successiva, oppure Windows 11 (per l'audio con Discord escluso).
- Connessione internet su entrambi i computer.
- Per il controller virtuale Xbox sull'host: driver [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases) installato una tantum.

## Note

- Il Setup non è ancora firmato digitalmente: Windows SmartScreen può mostrare l'avviso "non viene scaricato di frequente" per i file nuovi. È un avviso di reputazione, non un rilevamento virus.
- In caso di problemi di connessione, l'app scrive un file `FILIDESK.log` accanto all'eseguibile e in `%LocalAppData%\FiliDesk`, utile per capire dove si interrompe la sessione.
- La connessione è peer-to-peer via WebRTC; la segnalazione del codice passa dal servizio pubblico PeerJS.

## Sviluppo

Il progetto è in `windows/` (WinForms su .NET Framework, interfaccia in `template.html`). Le Release vengono compilate e pubblicate automaticamente da GitHub Actions quando cambia `release-version.txt`; i dettagli sugli aggiornamenti sono in `windows/AGGIORNAMENTI.md`.
