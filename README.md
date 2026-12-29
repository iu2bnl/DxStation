# DxStation

Log di stazione per radioamatori per Windows 10/11 (64 bit). L'installer pronto si scarica dalla pagina [Releases](https://github.com/iu2bnl/DxStation/releases/latest); il manuale d'uso è in [MANUALE.md](MANUALE.md).

## Com'è fatto

| Cartella | Contenuto |
|---|---|
| `src/Core` | Motore in C# (.NET 8): database SQLite, ADIF, paesi DXCC (`cty.csv`), servizi online, DX cluster, CAT Yaesu/rigctld/OmniRig (`Rig.cs`), invio a PSK Reporter (`PskReporter.cs`), uscite verso altri programmi (`Station.cs`, `WsjtxOut.cs`) |
| `src/Core/Dx` | Elenchi delle DXpedition, contest, avvisi, province cinesi e aggiornamenti, ripresi da DXAllert. I diplomi sono in `src/Core/Awards.cs`, i nodi del cluster in `ClusterHub.cs`, il passaggio da MyDxLog in `Migration.cs` |
| `src/Core/Digital` | SSTV (`Sstv.cs`), RTTY (`Rtty.cs`), Fox/Hound (`Fox.cs`), ricezione SuperFox (`SuperFox.cs`, GPL-3). Ricevitore e trasmettitore FT8/FT4/FT2 scritto per DxStation: audio di Windows, sincronismo, LDPC con ricerca ordinata, sottrazione dei segnali, messaggi a 77 bit, sequenza dei QSO (`Sequencer.cs`), audio in uscita, PTT e arresti di sicurezza (`Transmitter.cs`) |
| `src/Core/ContestRules.cs`, `ContestPanel.cs` | Regole dei contest (punti, moltiplicatori, scambi), punteggio, controllo dei doppi e Cabrillo |
| `src/Core/Extras.cs` | Registrazione dei QSO, propagazione, registro errori, QSL mancanti, controllo del ROS, copia di sicurezza completa (`FullBackup.cs`) e file WAV (`Wav.cs`) |
| `src/App` | Applicazione Windows (WPF + WebView2) e interfaccia in `wwwroot` (HTML/CSS/JavaScript, mappa con Leaflet) |
| `src/Tools` | Test automatici, etere e radio simulati, server di sviluppo |
| `installer` | Script Inno Setup |

L'interfaccia parla con il motore tramite messaggi JSON (`Backend.Handle`); password e chiavi sono cifrate con DPAPI e non raggiungono mai l'interfaccia.

## Compilare

Servono **.NET 8 SDK** e **Inno Setup 6.3+**.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Lo script esegue i test, pubblica l'app (self-contained, non richiede .NET sul PC di destinazione) e crea `dist\DxStation_setup.exe`. Se il progetto si trova in una cartella dal percorso molto lungo, indica una cartella di lavoro breve: `build.ps1 -WorkDir C:\b`.

## Strumenti di sviluppo

```powershell
dotnet run --project src/Tools -- test src/App          # test automatici
dotnet run --project src/Tools -- ftx FT8 file.wav       # decodifica un WAV a 12 kHz
dotnet run --project src/Tools -- ftx qso FT2 -8        # QSO completo fra due stazioni in un etere simulato
dotnet run --project src/Tools -- ftx sens 30           # sensibilità con segnali sintetici
dotnet run --project src/Tools -- ftx false 100         # false decodifiche su solo rumore
dotnet run --project src/Tools -- serve src/App/wwwroot src/App .\devdata 5177   # interfaccia nel browser (--fake-air FT2 --fake-rig: etere e FT-710 simulati)
```

La variabile d'ambiente `DXSTATION_DATA` sposta la cartella dei dati (utile per le prove); `DXSTATION_OFFLINE=1` non fa partire cluster, elenchi e controllo degli aggiornamenti.

## Stato delle verifiche

Verificato:

- Decodificatore FT8 confrontato con WSJT-X su 45 registrazioni reali (raccolta di prova di ft8_lib): ritrova 975 dei 980 messaggi di WSJT-X (99,5%) e ne trova 141 in più, in circa 1 secondo a intervallo.
- Sensibilità con segnali sintetici (50% di decodifica): circa -21,5 dB in FT8, -17,5 in FT4, -14,3 in FT2. False decodifiche: 2 in 540 intervalli di solo rumore.
- FT4 e FT2: toni confrontati con una ricostruzione indipendente dal sorgente pubblico di Decodium; **mai provati con registrazioni reali**.
- Audio di Windows provato riascoltando un segnale riprodotto dal PC; **non provato con una radio** (nessun ingresso audio collegato al PC di sviluppo).
- Trasmissione: QSO completi in tempo reale fra due stazioni simulate in FT8, FT4 e FT2 (rumore, PTT, orologio); QSO FT2 completo fra l'app installata e un secondo programma attraverso l'audio di Windows (DT -0,04 s); PTT via rigctld provato con un finto server; arresti di sicurezza provati uno per uno. **Mai provata con una radio**, né con una porta COM o OmniRig veri, né con QSO contro WSJT-X/JTDX/Decodium.
- CAT Yaesu FT-710: comandi presi dal manuale CAT e da Hamlib e provati con una **radio simulata** (ricerca della velocità, frequenza, modo, split, PTT, misuratori, comando rifiutato, radio muta, accensione). Al cambio di banda si controlla che restino DATA-U e frequenza esatta, con una simulazione che richiama il modo della banda e sposta il dial. Con una FT-710 vera la potenza letta in 40 m coincide con quella impostata; le scale di ROS e ALC sono indicative.
- Invio a PSK Reporter: formato controllato con l'esempio ufficiale e inviato solo a un ricevitore locale di prova, **mai al servizio reale**. Lo stesso vale per gli spot a DXSummit e al cluster.
- Uscite UDP e TCP provate con ricevitori locali, **non con GridTracker, JTAlert o DXKeeper**.
- Diplomi confrontati, QSO per QSO, con i riferimenti scritti da Log4OM in un log reale da 2121 QSO. Dove entrambi hanno un riferimento coincidono quasi sempre; le differenze sono una ventina di QSO, per lo più contee, zone e province scritte in modo diverso nel log. DxStation ne calcola anche per QSO in cui Log4OM non li aveva scritti.
- Elenchi di DXZone, 425 DX News, NG3K e DX-World, calendario WA7BNM e spot di DXSummit letti dal vivo. Più nodi del cluster e ricollegamento provati con server locali, **non con nodi veri**.
- Aggiornamento automatico: scaricamento e impronta provati con un finto server; **mai provato con una versione pubblicata**.
- **Con una FT-710 vera** (25 e 26 dicembre 2026, versione 2.9.1): tutti i 46 comandi della pagina SSB-CW letti, 45 impostati e riletti (tutti tranne l’accordatore), modi, tasti di banda da 160 a 6 m, VFO, split, memorie; DATA-U in FT8, FT4 e FT2 da qualunque modo di partenza; decodifica FT8 in 40 m; lettura CW di stazioni vere in 80 m; registratore; trasmissione CW dalla porta Standard; livello automatico FT8 a 5, 20 e 50 W (46 W con ALC a zero); due QSO FT8 completi in 40 m, dal CQ al log; doppio clic sugli spot del cluster in SSB, CW, FT4 e FT8. L’accordatore interno si accende e si spegne, ma sulla radio provata l’accordo **non parte** dal PC: il programma lo segnala.
- Audio della radio senza gli effetti di Windows: confronto sugli stessi quattro intervalli FT8 veri, 64 decodifiche con gli effetti e 71 senza; in 20 m gli effetti portavano il fruscio a −100 dB. Ricezione vera anche in FT4 (40 e 20 m) e FT2 (20 m). **Non provati in aria**: trasmissione in FT4 e FT2, una gara vera.
- Pagina SSB-CW (comandi della radio): il manuale CAT ufficiale della FT-710 non era leggibile; i comandi vengono dal manuale della FTDX10 (stessa generazione) e da Hamlib, provati quasi tutti solo con la **radio simulata**. I più incerti sono quelli dello scope. Video dall'acquisitore HDMI/USB **mai provato con un acquisitore**.
- Lettura CW nella pagina SSB-CW: la lettura usa una rete neurale (motore AI) addestrata solo su CW sintetico. È provata con segnali sintetici (da 12 a 35 parole al minuto, rumore, evanescenza, scariche, stazioni vicine, manipolazione irregolare, due stazioni che si alternano) e manipolazione misurata su una porta COM simulata; con stazioni vere legge nominativi e rapporti ma sbaglia spesso gli spazi; col solo rumore può ancora uscire qualche lettera.
- Contest, registratore, ROS, propagazione, QSL mancanti, copia completa con cloud e ripristino: provati con radio, audio e cartella del cloud **simulati**; **mai con la FT-710 né con OneDrive o Google Drive veri**.
- 1023 controlli automatici: regole e pagina dei contest, sincronizzazione con QRZ.com, Club Log, eQSL e HRDLog (finto server), lettura CW con i due motori, trasmissione CW, livello automatico, DXpedition, contest, spot e avvisi, diplomi, aggiornamento dei dati del log, passaggio da MyDxLog, ADIF, locatori e distanze, paesi DXCC, protocollo UDP verso altri programmi, parser del cluster, database, cifratura dei segreti, Cabrillo, modifica multipla, profili di stazione, lettura delle risposte di PSK Reporter e della scheda QRZ.com.
- PSK Reporter: indirizzo e parametri presi dalla documentazione ufficiale (pskreporter.info/pskdev.html) e formato della risposta controllato con una richiesta reale, che però non conteneva rapporti; la mappa «Dove mi sentono» e la scheda QRZ.com sono state provate con dati finti.
- Importazione ADIF provata con un log reale di Log4OM da 2121 QSO e 84 campi: nessun errore; riesportando cambiano solo latitudine e longitudine dei 113 QSO che le avevano a zero, calcolate dal locatore.
- Fox e Hound (FT8): un Fox e due Hound in etere simulato, QSO completi con rapporti giusti, PTT rilasciati e Hound tornate sulla frequenza di chiamata; Fox provato anche nella scheda con la stazione simulata. **Mai provati in aria.**
- SuperFox in ricezione: i toni ricostruiti dai simboli coincidono uno per uno con una trasmissione vera di WSJT-X 3.0.2 (registrata da JTDX_CONTEST), e i nove messaggi vengono letti dall'audio, anche deboli e 40 Hz fuori centro (circa 0,3 s a intervallo). Provato con FSK semplice, **non con il GFSK di un Fox vero né in aria**; la firma del Fox non si verifica.
- RTTY: lettore e generatore AFSK provati con segnali sintetici (rumore, mark/space invertiti, segnale fuori sintonia e in deriva, solo rumore); scheda e trasmissione provate con la radio simulata. **Mai provati con una radio né in aria.**
- RTTY-L e RTTY-U (FSK su una linea della porta COM, PTT dal CAT): provati con la radio simulata; **tempi della manipolazione FSK mai misurati su una radio vera**.
- SSTV (Martin, Scottie, Robot, PD): ogni modo generato e riletto con rumore e con 300 ppm di differenza fra le schede audio, anche a 48 kHz; scheda provata nel browser con trasmissione simulata e prova del ricevitore. **Mai provata con una radio, né contro MMSSTV o altri programmi**: la conversione dei colori dei modi Robot e PD segue quella di slowrx.
- Interfaccia provata schermata per schermata con l'etere simulato, in italiano e in inglese.
- Installer compilato e installato sopra MyDxLog 1.7.0 (dati copiati, vecchio programma rimosso, dati vecchi intatti), avviato (QSO FT2 attraverso l'audio di Windows, mappa con zone CQ/ITU e paesi DXCC) e disinstallato.

Servizi online: QRZ.com (carico e scarico del logbook) seguendo la guida ufficiale delle API letta a dicembre 2026; Club Log con il token personale della nuova API REST (provata in sola lettura sul log vero), HRDLog e eQSL confrontati con un altro programma di log open source e con le risposte vere dei server; gli errori di partenza sono stati letti in un DxStation installato con account reali. Tutto il giro (coda, QSO rifiutati, scarico a pagine) è provato con un finto server, **non ancora caricando QSO veri con la nuova versione**. Scritti senza provarli con account reali: LoTW (TQSL) e lookup HamQTH/QRZ. Non provato dal vivo anche il CAT via rigctld e **OmniRig** (non installato sul PC di sviluppo).

Limiti noti:

- I paesi DXCC sulla mappa sono segni al centro di ogni entità, non i confini colorati.
- Contest: punteggio stimato da regole lette a dicembre 2026 (ARI DX solo dal calendario WA7BNM); niente EDI, SO2R o rete. La pagina è provata con la radio vera per banda, frequenza e tasti F, **mai in una gara vera**.
- Il Cabrillo esportato dal Log (non dalla pagina Contest) è generico: lo scambio viene da STX/SRX o dalla zona CQ e va adattato al regolamento del contest.
- La traduzione inglese è applicata al volo sui testi dell'interfaccia (`wwwroot/js/i18n.js`); i dettagli di alcuni errori dei servizi online restano in italiano.

## Licenza

DxStation è distribuito con la **GNU General Public License versione 3** (file LICENSE), perché contiene codice GPL-3: il ricevitore SuperFox è un porting in C# di quello di WSJT-X (lib/superfox, K1JT e altri) e del decodificatore polare q-ario di Nico Palermo IV3NWV (
p_qpc.c), in src/Core/Digital/SuperFox.cs. Le posizioni dei simboli nel codice polare non vengono dal file riservato di WSJT-X qpc_n127k50q128.c: sono quelle misurate da JTDX_CONTEST (CE3TSK, qpc_measured.c) sul segnale trasmesso da WSJT-X. L'impronta di controllo è lookup3 di Bob Jenkins (pubblico dominio).

## Licenze di terze parti

Tabelle LDPC di ft8_lib (Kārlis Goba, MIT, `wwwroot/data/ft8_lib-LICENSE.txt`), NAudio (MIT), Leaflet (BSD-2), bandiere di flagcdn.com (pubblico dominio), tabella paese-bandiera ricavata da K0SWE dxcc-json (Apache 2.0, `wwwroot/data/dxcc-json-LICENSE.txt`), grafica ripresa da DXAllert, contee USA di us-atlas e topojson-client (ISC, licenze in `wwwroot/maps`), confini di stati e province di Natural Earth (pubblico dominio), HtmlAgilityPack (MIT), dati mappa © OpenStreetMap, `cty.csv` di country-files.com (AD1C), confini delle zone CQ/ITU di HB9HIL (MIT, `wwwroot/data/ZONES-LICENSE.txt`), Microsoft.Data.Sqlite e WebView2 (Microsoft).
