# DxStation per Mac (Apple Silicon)

## Installazione
1. Doppio clic su DxStation-mac-arm64.zip, poi trascina DxStation in Applicazioni.
2. Se macOS la blocca: Impostazioni di Sistema > Privacy e sicurezza > "Apri comunque".
3. Consenti l'accesso al microfono: e' l'audio della radio. Consenti anche il Portachiavi.

## Radio FT-710
- Impostazioni > Radio: Yaesu via USB, porta /dev/cu.usbserial... o /dev/cu.SLAB_USBtoUART
  (prova il rilevamento automatico). Se non compare nessuna porta installa il driver
  Silicon Labs "CP210x VCP" per macOS.
- Audio: USB Audio CODEC, sia in ingresso sia in uscita.
- Prima trasmissione a bassa potenza o su carico fittizio.

## Differenze rispetto a Windows
- Niente OmniRig, icona vicino all'orologio, avvio automatico.
- Aggiornamento automatico: come su Windows, ma solo se nella release c'è anche
  DxStation-mac-arm64.zip. L'app deve stare in Applicazioni (non aperta dai Download):
  si chiude, viene sostituita e si riapre. Registro in logs/aggiornamento.log.
  Dopo un aggiornamento macOS può richiedere di nuovo il permesso per il Portachiavi.
- Dati in ~/Library/Application Support/DxStation.
- Una copia di sicurezza fatta su Windows si ripristina; le password vanno riscritte.

## Da provare (mai provato su un Mac vero)
Avvio dell'app, audio, CAT, PTT, chiusura con Cmd+Q, avvisi, importazione ed
esportazione ADIF, scelta di file e cartelle, video dell'acquisitore.

## Pubblicazione
La compilazione automatica su GitHub (.github/workflows/mac.yml) è disattivata:
i Mac virtuali di GitHub erano quasi sempre occupati. Si riattiva dalla scheda
Actions o con: gh workflow enable mac.yml -R iu2bnl/DxStation
Per ora lo zip si fa su un Mac e si allega alla release già pubblicata (senza lo zip i Mac non si aggiornano):
  ./build-mac.sh
  gh release upload vX.Y.Z dist/mac/DxStation-mac-arm64.zip --clobber -R iu2bnl/DxStation

## Sviluppo
Codice specifico: src/Mac, src/Core/Platform, build-mac.sh.
Compilare: ./build-mac.sh (.NET 8 SDK, python3 con Pillow).
Test: dotnet run -c Release --project src/Tools -- test src/App
