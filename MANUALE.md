# DxStation — manuale rapido

DxStation è un log di stazione per radioamatori: riceve e trasmette in FT8, FT4 e FT2 e registra da solo i QSO, permette l'inserimento manuale per fonia e CW, mostra su una mappa le stazioni ricevute e carica i QSO sui principali log online. Dalla versione 2.0 segue anche DXpedition, cluster e contest, ti avvisa quando una DXpedition va in aria e calcola i diplomi.

## Installazione

1. Avvia `DxStation_setup.exe` (Windows 10 o 11 a 64 bit).
2. L'installer non è firmato: se Windows SmartScreen mostra un avviso, scegli **Ulteriori informazioni → Esegui comunque**.
3. Al primo avvio inserisci nominativo e locatore.

**Se usavi MyDxLog**: chiudilo e avvia l'installer. DxStation ne prende il posto e al primo avvio copia log, impostazioni e password. I dati di MyDxLog restano intatti in `%APPDATA%\MyDxLog`.

**Se usavi DXAllert**: in **Impostazioni → DX e avvisi** premi **Riprendi da DXAllert** per portare qui nodi del cluster, preferiti, avvisi e accesso a QRZ.com. DXAllert non viene modificato.

I tuoi dati stanno in `%APPDATA%\DxStation` (database, copie di sicurezza, log diagnostico) e non vengono toccati da aggiornamenti o disinstallazione.

## Yaesu FT-710: collegamento passo per passo

**Nella radio** (i nomi dei menu possono cambiare con il firmware: fa fede il manuale Yaesu)

1. Installa sul PC il driver USB Yaesu e collega la radio con il cavo USB. In Gestione dispositivi compaiono due porte: **Enhanced COM Port** (CAT) e **Standard COM Port** (linee RTS/DTR). Compare anche la scheda audio **USB Audio CODEC**.
2. Per il modo dati scegli come sorgente audio l'USB (voce *DATA MOD SOURCE* o equivalente). DxStation non cambia i menu della radio.
3. Filtro largo (circa 3 kHz) e processore vocale spento.

**In DxStation**

1. Chiudi ogni altro programma che usa il CAT (anche JTDX o WSJT-X): **una porta COM la può usare un solo programma alla volta**.
2. **Impostazioni → Radio → Configura per FT-710**: cerca la radio su tutte le porte COM, trova da solo la velocità e imposta modo DATA-U, split «Fake It» e PTT via CAT.
3. **Prova CAT** deve mostrare modello e frequenza. **Prova PTT** manda la radio in trasmissione per tre secondi senza audio.
4. **Impostazioni → Audio**: scegli «USB Audio CODEC» come ingresso e come uscita.
5. Pagina **FT8-FT4-FT2 → Avvia la ricezione**, poi **Accorda** a bassa potenza per qualche secondo: con **Auto** acceso, accanto a **Pwr**, il livello si regola da solo.

Sotto la frequenza leggi S-meter in ricezione e potenza, ROS e ALC in trasmissione. I valori sono ricavati dalle tabelle di conversione note per questa serie di radio: considerali indicativi.

Con lo stesso protocollo sono previste anche FTDX10, FTDX101, FT-991A e FT-891. Per le altre radio usa Hamlib `rigctld` oppure OmniRig.

## FT8-FT4-FT2: ricezione e trasmissione senza altri programmi

La pagina **FT8-FT4-FT2** decodifica direttamente l'audio della radio, senza WSJT-X né JTDX.

1. Collega l'uscita audio della radio al PC (interfaccia USB, cavo o scheda audio esterna) e metti la radio in **USB / DATA-U** con il filtro largo (3 kHz).
2. Scegli l'**ingresso audio** e, se serve, il canale (molte radio escono solo sul sinistro). Nel gruppo «Audio riprodotto dal PC» trovi le uscite: servono a decodificare ciò che il computer sta suonando, per esempio un ricevitore sul web (WebSDR).
3. Scegli modo (**FT8, FT4, FT2**) e banda. Con il CAT attivo la radio va da sola sulla frequenza esatta e in **DATA-U**, anche se per quella banda ricordava LSB o USB; altrimenti sintonizzala sulla frequenza indicata. FT8, FT4 e FT2 usano DATA-U su tutte le bande, comprese 160, 80 e 40 metri. Se sposti la radio su un altro modo compare il pulsante **Metti in DATA-U**. Il modo si sceglie in **Impostazioni → Radio**.
4. Premi **Avvia la ricezione**. Il livello ideale sta a metà barra; se diventa rossa abbassa il volume d'ingresso.

- I nominativi compaiono **già durante l'intervallo**: in FT8 dopo circa 11 secondi su 15, in FT4 dopo circa 5 su 7,5. DxStation decodifica prima l'audio arrivato fin lì, poi ripete alla fine con tutto il messaggio e aggiunge solo le stazioni mancanti, di solito le più deboli. In FT2 l'ascolto è già continuo.
- Nella barra in alto, a sinistra del tuo nominativo e visibile da ogni pagina, c'è il **Kp attuale**, l'indice geomagnetico stimato dal NOAA (aggiornato ogni cinque minuti): verde calmo, giallo attivo, rosso tempesta da G1 a G5. Senza Internet non compare.
- In alto c'è lo **spettro** in tempo reale (in ambra i picchi recenti); sotto, il **waterfall** da 0 a 3500 Hz, con una riga e l'ora a ogni intervallo e i nominativi sopra i segnali. Portando il mouse sul waterfall trovi **colori**, **luminosità**, **contrasto** e **Nomi**; trascinando il bordo inferiore ne cambi l'altezza (doppio clic: automatica).
- I pulsanti **Waterfall** e **Mappa**, in alto a destra, li mostrano o li nascondono.
- Accanto c'è la **mappa** della banda in uso. I punti pieni sono le stazioni ricevute negli ultimi 15 minuti, più vive se appena arrivate. Quelli con il bordo bianco sono le stazioni che **ti hanno sentito** nell'ultima ora secondo PSK Reporter. La stazione che stai collegando lampeggia ed è unita a te da una linea: rossa quando trasmetti, gialla quando ascolti. Le etichette in alto accendono e spengono i due gruppi; il doppio clic su una stazione ricevuta la chiama. Il pulsante **Mappa** nasconde il riquadro.
- PSK Reporter si può interrogare al massimo ogni 5 minuti: «Mi sentono» si aggiorna con quel ritmo, e mostra qualcosa solo dopo che hai trasmesso.
- A sinistra c'è **Attività di banda** con tutti i messaggi; a destra **Frequenza RX**, con quello che trasmetti, quello che è per te e ciò che arriva sulla frequenza che segui (riga verde, `Ctrl`+clic sul waterfall).
- **Solo nuovi** nasconde chi hai già collegato sulla banda. In **Cercati** scrivi nominativi, prefissi o locatori da evidenziare.
- Durante un QSO la **mappa** a destra inquadra le due stazioni; quando il QSO finisce, o lo fermi, dopo qualche secondo torna alla vista di prima.
- I messaggi compaiono anche sulla Mappa. Il doppio clic chiama la stazione, se hai configurato la trasmissione; altrimenti prepara un nuovo QSO.
- L'**ora di Windows** deve essere giusta entro circa un secondo: se non lo è, il programma te lo dice. FT2 è più tollerante perché viene cercato in modo continuo.
- In **Impostazioni → FT8-FT4-FT2** puoi avviarlo insieme al programma, cambiare la fascia da decodificare, i caratteri e l'ordine dei messaggi, salvare l'audio in WAV e scrivere `ALL.TXT`.

## Trasmettere in FT8, FT4 e FT2

> **Prima volta:** fai la prova su un carico fittizio o a bassa potenza, e resta sempre vicino alla radio mentre trasmetti. Come per ogni programma digitale, se il PC si blocca del tutto la radio potrebbe restare in trasmissione: attiva il limite di tempo (TOT) della radio.

**Configurazione** (pagina FT8-FT4-FT2 → **Configura…**):

1. **Uscita audio verso la radio**: la scheda della radio, non gli altoparlanti. Non deve essere l'uscita predefinita di Windows, altrimenti i suoni di sistema vanno in aria.
2. **Comando di trasmissione (PTT)**: *CAT* (attiva prima la radio in Impostazioni → Radio), *porta COM* con linea RTS o DTR, oppure *VOX* della radio. La porta COM può essere la stessa del CAT di DxStation, ma non può essere condivisa con un altro programma.
3. **Livello**: con **Auto** acceso (accanto a **Pwr**, lo è già in partenza) il programma legge potenza e ALC dalla radio durante ogni trasmissione FT8, FT4 e FT2 e corregge il livello: sale fino alla potenza impostata sulla radio e scende appena l'ALC si muove. Il valore trovato si ricorda per ogni banda e modo. Per partire già a posto premi **Accorda** per qualche secondo. Se muovi il cursore a mano, Auto si spegne; premilo per riaccenderlo. Se diventa giallo, passa il mouse sopra per sapere perché: di solito il volume di Windows dell'uscita è troppo basso, il ROS è alto o la radio non fornisce i misuratori via CAT.
   Senza Auto: premi **Accorda** (tono fisso, 10 secondi se non cambi la durata) e muovi il cursore finché l'ALC della radio resta a zero. Premi di nuovo per fermare.

**Fare un QSO**

- **Rispondere a un CQ**: doppio clic sul messaggio, in FT8-FT4-FT2 o Mappa. **La radio va in trasmissione subito**, anche se il tuo turno è già iniziato: DxStation salta la parte di messaggio già passata (fino a circa 4,7 s dall'inizio in FT8, 2 s in FT4, 1,2 s in FT2). Se è più tardi, o se sta trasmettendo l'altra stazione, parte al turno successivo e ti dice fra quanti secondi. La sequenza va avanti da sola: locatore, rapporto, RR73, 73.
- **Chiamare CQ**: pulsante **Chiama CQ**, con un'eventuale indicazione (DX, EU, POTA…) e la scelta degli intervalli pari o dispari. Risponde da solo alla prima stazione che chiama; si può disattivare in Configura.
- **Scrivere una stazione a mano**: inserisci DX Call (e, se vuoi, DX Grid e rapporto) e premi **Genera**: i messaggi sono pronti ma non parte nulla finché non premi **Abilita TX**. Se la stazione è stata sentita da poco, frequenza e intervalli si scelgono da soli.
- **Cambiare messaggio**: clic su una riga da **Tx 1** a **Tx 6**. Verrà trasmesso nel prossimo intervallo.
- **Intervalli**: il pulsante **TX 00/30 – 15/45** (pari/dispari in FT4 e FT2) dice quando trasmetti; un clic lo cambia.
- **RRR** conferma con RRR invece che con RR73. **Salta Tx1** risponde a un CQ direttamente con il rapporto. **Anche già collegati** decide se rispondere da solo a chi è già nel log su quella banda.
- **Registra QSO** apre la scheda già compilata, **Cancella** svuota «Frequenza RX», **Azzera DX** ferma tutto e dimentica la stazione.
- **Frequenza**: clic sul waterfall (banda rossa), oppure **Libera** per cercarne una senza segnali. I pulsanti ▲ e ▼ copiano la frequenza RX sulla TX e viceversa. Con **Blocca TX** resta ferma anche quando rispondi a una stazione.
- A QSO concluso il collegamento entra nel log con rapporti, locatore, frequenza e potenza, e la trasmissione si spegne. In **Impostazioni → FT8-FT4-FT2** puoi chiedere una conferma prima del salvataggio.
- **Split** (Impostazioni → Radio): *Fake It* sposta il dial solo mentre trasmetti, *VFO B* usa lo split della radio. In entrambi i casi la nota audio resta fra 1500 e 2000 Hz e le armoniche non escono.

**Fermarsi**: tasto `Esc` o pulsante rosso **Ferma TX**, da qualsiasi pagina. La trasmissione si ferma da sola anche quando:

- passano 6 minuti senza risposta (si cambia in Configura);
- la stazione che chiami risponde a un altro;
- cambi banda, modo o impostazioni, o si interrompe la ricezione;
- la radio non risponde ai comandi;
- un messaggio dura più del previsto.

DxStation non trasmette fuori dalle bande radioamatoriali né, con il CAT attivo, se la radio è in LSB, CW, AM, FM o RTTY. Rispettare il piano di banda, i limiti di potenza e le regole del tuo Paese resta compito tuo.

Non ci sono: scambi da contest, testo libero e CQ continuo dopo ogni QSO: ogni collegamento lo avvii tu. Senza split, se il tono è sotto i 1000 Hz circa, tieni il livello basso per non trasmettere armoniche.

### Chiamata automatica

Il pulsante **Chiamata automatica** chiama da solo le stazioni in CQ, fa il QSO, lo mette a log e passa alla successiva. Chi non risponde dopo 4 trasmissioni viene lasciato e non si richiama per un'ora; tutto si ferma dopo i minuti scelti in **Ferma dopo** senza usare il PC.

- **Nuovo paese**, **Nuova banda**, **Nuovo loc.**: chiama le stazioni nuove per il log.
- **CQ**: nessuna ricerca, solo CQ col tuo nominativo; risponde a chi chiama e dopo il QSO riprende il CQ.
- **Nominativo con**: scrivi una parte del nominativo nel campo, per esempio **WWA** nelle gare WWA, e spunta la casella **Nominativo con** per accendere il filtro (il testo resta scritto anche a casella tolta). Si chiamano solo le stazioni in CQ che la contengono, una alla volta, anche se sono già a log, purché l'ultimo QSO con loro su quella banda sia di più di 32 giorni fa (collegata ieri in 40 m, oggi la chiama in 20 m). Valgono anche i CQ di gara («CQ WWA ...»). Con il filtro acceso Nuovo paese, Nuova banda e Nuovo loc. diventano grigie perché non contano; togli la spunta per tornare alla ricerca normale. Spuntare CQ spegne il filtro.
- **Chi ti chiama ha la precedenza**: se mentre chiami una stazione che non ha ancora risposto un'altra ti chiama o ti manda il rapporto (anche dentro un messaggio doppio come «OK6DM RR73; IU2BNL <LZ0WWA> -14»), DxStation risponde a quella, chiude il QSO e poi riprende le chiamate automatiche. Un QSO già avviato si finisce prima. Chi è già a log su quella banda viene ignorato, a meno che sia spuntato **Anche già collegati**.
- Mentre è accesa, il pulsante **Chiamata automatica: attiva** lampeggia.

### DXpedition: Hound, Fox e SuperFox

Nella riga **DXpedition** della scheda FT8-FT4-FT2 scegli il modo. Funziona solo in FT8.

- **Hound**: per chiamare una DXpedition che lavora in Fox/Hound. Il doppio clic sul Fox lo chiama sopra i 1000 Hz. Quando il Fox ti manda il rapporto, la risposta va da sola sulla sua frequenza; il QSO va a log con il suo RR73, senza il tuo 73, e poi torni sulla frequenza di chiamata.
- **SuperFox**: casella accanto a Hound, se la DXpedition trasmette in SuperFox (un solo segnale largo 1,5 kHz da 750 Hz). DxStation legge il SuperFox in ogni intervallo pari e mostra i suoi messaggi nell'Attività di banda come gli altri. Con SuperFox chiami dove vuoi e non cambi frequenza. La firma del Fox (verifica online) non viene controllata.
- **Fox**: sei tu la DXpedition. **Avvia Fox** chiama CQ nel primo intervallo e lavora fino a 5 stazioni insieme (Messaggi 1-5), a 60 Hz l'una dall'altra a partire da «da Hz» (300 di solito). Chi ti chiama entra in coda da solo (**Coda automatica**) oppure con un doppio clic nell'elenco. Il QSO va a log quando trasmetti l'RR73; chi non risponde a tre rapporti viene lasciato.

## Attività di banda e Mappa

- **Attività di banda**, nella pagina FT8-FT4-FT2, elenca in tempo reale ciò che ricevi, colorando paesi, bande e locatori nuovi; la **Mappa** mostra le stazioni ricevute.
- **Doppio clic** su una stazione, nell'elenco o sulla mappa: DxStation la chiama. **La radio va in trasmissione, subito se il turno è quello giusto.** La stazione deve essere stata sentita negli ultimi 5 minuti, sulla banda e nel modo attuali.
- La colonna **Novità** dice che cosa ti manca: **Nuovo paese**, **Nuova banda** (paese mai collegato su quella banda), **Nuovo loc.**, oppure **Già a log** se hai già collegato quella stazione sulla banda.
- Sempre in **Novità**: **On Air** è una DXpedition o stazione speciale in corso secondo gli elenchi di DxStation; **In contest** è una stazione che sta mandando messaggi da contest (CQ TEST, scambi con numero o zona…). Passaci sopra il mouse per i dettagli.
- In **Frequenza RX** i tuoi messaggi hanno lo sfondo ambra e «Inviato», quelli diretti a te lo sfondo verde e «Per me». Il tuo nominativo è sempre evidenziato.
- **Misura delle finestre**: trascina i bordi fra waterfall, mappa, Attività di banda e Frequenza RX; doppio clic sul bordo per tornare alla misura automatica. Il pulsante **⛶** porta una finestra a tutta pagina, **Esc** la riporta com'era. Le misure restano.
- Una riga con ora, banda e numero di messaggi separa ogni intervallo da quello precedente. Si toglie in **Impostazioni → FT8-FT4-FT2**.

DxStation non si collega a WSJT-X e JTDX: riceve, trasmette e registra da solo. Per portare nel log i QSO fatti con altri programmi importa il loro file ADIF dalla pagina **Log**.

## SSB-CW-RTTY: la radio, il nuovo QSO, il CW e l'RTTY in una pagina

La pagina **Stazione → SSB-CW-RTTY** riunisce radio, CW e RTTY. In alto, accanto alla banda, i pulsanti **SSB**, **CW** e **RTTY** mettono la radio nel modo scelto e cambiano il riquadro di lettura: con SSB e CW c'è la **Lettura CW**, con RTTY la **Lettura RTTY** (la pagina si ricostruisce, la radio resta sulla stessa banda). All'apertura la pagina segue il modo della radio, altrimenti l'ultima scelta. I riquadri sono quattro:

| | A sinistra | A destra |
|---|---|---|
| **In alto** | Display della radio | Nuovo QSO |
| **In basso** | Lettura CW (e trasmissione da tastiera) | Comandi della radio: frequenza attiva, ricevitore, VFO, filtri… |

- **Misura dei riquadri**: trascina il bordo fra le due colonne per la larghezza, e il bordo fra i due riquadri di ogni colonna per l'altezza. Doppio clic su un bordo: misura di partenza.
- **Spostare un riquadro**: trascina il simbolo **⠿** nella sua intestazione sopra un altro riquadro: i due si scambiano di posto. Restano sempre quattro riquadri, due per colonna.
- **Disposizione di partenza**, in alto: rimette posti e misure come all'inizio. Le misure e i posti scelti restano anche alla prossima apertura.
- **Banda, SSB e CW**, in alto accanto al nome della radio: come nella pagina FT8-FT4-FT2, scegli la banda e il modo. La radio va sull'ultima frequenza che hai usato su quella banda in quel modo; la prima volta su una frequenza tipica (per esempio 7,150 MHz in SSB e 7,025 MHz in CW). In SSB va in LSB sotto i 10 MHz e in USB sopra. In 30 metri la fonia non è permessa e la radio resta in CW.

Il programma comanda la radio con il cavo USB già usato per il CAT. Ogni valore mostrato è **riletto dalla radio**, quindi segue anche le manopole. Servono il collegamento diretto Yaesu (Impostazioni → Radio) e la radio accesa; con rigctld e OmniRig restano solo frequenza e modo.

- **Frequenza**: rotella del mouse sopra una cifra, clic sulla metà alta o bassa della cifra, MHz scritti a mano, tasti di banda, oppure **Sintonia elastica** (tira dal centro, rilascia per fermarti).
- **Cluster SSB e CW**: nel display compaiono i nominativi arrivati dal cluster negli ultimi 30 minuti, in giallo SSB e in verde acqua CW; fucsia è un paese nuovo, ambra una banda nuova, sbiadito una stazione già collegata. La striscia copre da ±2 a ±100 kHz intorno alla frequenza (di partenza ±5 kHz, come lo scope della radio a 10 kHz) e ha la stessa scala del waterfall; quelli che cadono nell'audio ricevuto sono scritti anche sopra il waterfall. **Un clic** porta la radio sulla frequenza e nel modo giusto e scrive il nominativo in Nuovo QSO. Serve il cluster collegato (pagina **DX Cluster**).
- **Nuovo QSO**: è lo stesso modulo della pagina Nuovo QSO. Banda, frequenza e modo seguono la radio (DATA-U diventa FT8: cambialo se usi un altro modo digitale). Invio salva.
- **Avvia la ricezione**, sopra il display: accende spettro e waterfall dell'audio in qualunque modo (SSB, CW…), senza decodificare. È separata dalla ricezione della pagina FT8-FT4-FT2 e **una spegne l'altra**. L'ingresso audio è lo stesso, scelto nella pagina FT8-FT4-FT2. Quando torni a FT8-FT4-FT2 e avvii la ricezione, la radio va in DATA-U sulla frequenza abituale della banda.
- **Comandi della radio**: Frequenza attiva e Ricevitore, poi Controllo VFO e Riduzione del rumore, infine gli altri pannelli, chiusi in partenza. I pannelli sono Ricevitore, Filtri, VFO, Memorie, Display della radio, Riduzione del rumore, Clarifier, Trasmissione, CW. Si aprono e chiudono con la freccia e si spostano trascinando il titolo: la disposizione resta. Lo scope sullo schermo della radio si regola in **Display della radio**.
- **Comandi in grigio**: la radio li ha rifiutati, di solito perché nel modo attuale non valgono.
- **PTT**: trasmette **solo finché lo tieni premuto**. Si ferma anche se il programma si blocca o perde il primo piano, e comunque dopo tre minuti. PTT e **Accorda** non funzionano fuori dalle bande radioamatoriali.
- **Schermo vero della radio**: via CAT non si può leggere. Per vederlo serve un acquisitore HDMI/USB collegato all'uscita video della radio: poi premi **Mostra lo schermo della radio**. Senza, il programma disegna un suo display e, a ricezione avviata, spettro e waterfall dell'**audio** (circa 3,5 kHz), non lo scope della radio. Come sulla radio, la frequenza della radio sta al centro e la scala va da −span a +span (scelta accanto a «Cluster»): l'audio riempie solo la parte che passa nel filtro (in USB e CW a destra del centro, in LSB a sinistra), il resto resta nero perché la radio non lo manda al PC.
- Se cambi modo o accendi lo split e poi chiami in FT8, il programma rimette da solo DATA-U e toglie lo split prima di trasmettere.
- **Avviso dal cluster**: sopra i riquadri compare una riga quando, **sulla banda dove sei**, il cluster segnala in SSB o CW un **paese nuovo** (fucsia) o una **banda nuova** (ambra) negli ultimi 15 minuti, con un suono (lo stesso interruttore del suono degli avvisi DX, in Impostazioni → DX e avvisi). **Vai** porta la radio sulla stazione e scrive il nominativo nel Nuovo QSO; **×** nasconde quell'avviso.
- **Accorda** avvia l'accordatore interno. Alcune FT-710 accettano il comando ma non fanno partire l'accordo: in quel caso DxStation te lo dice, e devi tenere premuto **TUNE** sulla radio.
- **Antenna (ROS)**, fra i pannelli dei comandi: a ogni trasmissione, in qualunque modo e con almeno 3 W, il programma legge il ROS dalla radio e lo salva per banda. Se cambia molto rispetto ai giorni precedenti (almeno 0,4, o un quarto del valore abituale) oppure supera 3 senza una storia, compare un avviso: controlla antenna, cavo e accordatore. Per ogni banda vedi l'ultimo valore e quello abituale.

### Contest in SSB e CW

Il contest si sceglie e si gestisce nella pagina **Contest** (vedi più avanti): il pulsante **Contest** nell'intestazione del Nuovo QSO la apre. Mentre è attivo puoi registrare anche da qui.

- Con il contest attivo, sopra il modulo vedi il **numero da inviare** in grande (in fonia lo leggi tu), il campo **Ricevuto** per lo scambio dell'altra stazione e il contatore dei QSO.
- **DOPPIO** in rosso: quel nominativo è già a log nel contest, sulla stessa banda e nello stesso modo. Il programma lo dice, ma non ti impedisce di salvare.
- Ogni QSO salvato riceve CONTEST_ID, il numero inviato (STX), lo scambio fisso (STX_STRING) e quanto hai scritto in Ricevuto (SRX se è un numero, altrimenti SRX_STRING). Poi il numero avanza da solo; riparte dall'ultimo salvato con quel nome anche dopo una chiusura.
- **In CW** i tasti F1-F12 usano un gruppo di testi da contest (CQ TEST, scambio, TU…) con {NR} per il numero, {EXCH} per lo scambio fisso e {SENT} per lo scambio completo; si cambiano con ☰ mentre il contest è attivo.
- **Chiudi il contest** nella pagina Contest: il Nuovo QSO torna normale.

### Registrazione dei QSO

Con la ricezione avviata nella pagina SSB-CW-RTTY (o in FT8-FT4-FT2) il programma tiene in memoria gli ultimi 12 minuti di audio ricevuto. Quando salvi un QSO in **SSB, CW, AM o FM** dalla pagina SSB-CW, salva anche l'audio, dal momento in cui hai scritto il nominativo (10 secondi prima) fino al salvataggio, al massimo 10 minuti. Senza nominativo scritto prende gli ultimi 90 secondi.

- Nella pagina **Log**, selezionando il QSO compare **Registrazione del QSO** con il lettore: **Ascolta** e **Cancella la registrazione**.
- I file sono in `%APPDATA%\DxStation\rec`, un WAV per QSO (circa 1,4 MB al minuto). Cancellando il QSO si cancella anche la registrazione.
- Si spegne con ☰ → «Registra l'audio dei QSO». Si registra solo quello che arriva dalla radio, non la tua voce in trasmissione.

## CW: leggere e trasmettere da tastiera

Nel riquadro **Lettura CW** della pagina **SSB-CW-RTTY** si legge il CW e si trasmette dalla tastiera del PC.

**Leggere.** Metti la radio in CW e premi **Avvia la ricezione**. Il programma segue da solo la nota più forte e la velocità. Ogni stazione ha una lettera e un colore (A, B…): cambiano quando cambiano nota o velocità. In grigio ci sono le ultime lettere, che possono ancora cambiare.

- **Motore AI**: le lettere le riconosce una rete neurale inclusa nel programma, addestrata su molte ore di CW simulato con rumore, evanescenza, scariche, stazioni vicine e manipolazione a mano. Funziona senza internet e senza installare altro. Rispetto al motore classico sbaglia molto meno con evanescenza, scariche e segnali deboli, e usa circa un decimo di un core del processore mentre c'è un segnale. Nelle impostazioni (☰), alla voce **Motore di lettura**, si può tornare al motore **Classico**. La nota e la velocità le misura comunque il motore classico.
- **Clic sul waterfall**: legge la nota in quel punto, utile con più segnali vicini. **Nota automatica** torna a seguire la più forte. La fascia verde è la zona in cui cerca la nota.
- **Clic su un nominativo**: va nel Nuovo QSO. **Clic su un rapporto** (599, 5NN): va in RST ricevuto.
- **Copia**, **Cancella** e **Salva…** (file di testo) riguardano la lettura.
- La lettura è affidabile con segnali che a orecchio si sentono bene. Con segnali al limite, forte evanescenza, o una mano molto irregolare, le lettere sbagliate aumentano.

**Preparare la trasmissione** (pulsante **☰**):

1. **Porta COM del tasto**: la FT-710 crea due porte sul cavo USB. Il CAT usa quella «Enhanced»; per il tasto scegli la «Standard».
2. **Tasto** linea RTS e **PTT** linea DTR sono i valori di partenza. Il PTT può passare anche dal CAT, oppure essere lasciato al break-in della radio.
3. Nel menu CW della radio imposta **PC KEYING** sulla stessa linea del tasto (RTS). Se vuoi il PTT su DTR, controlla nel menu anche la linea scelta per il PTT da USB.
4. Fai la prima prova a bassa potenza o su un carico fittizio.

**Trasmettere.** Scrivi il testo e premi **Invio**. Puoi aggiungere altro testo mentre trasmette. **WPM** cambia la velocità anche a metà. **Esc** o **Ferma** interrompono subito. I tasti **F1-F12** inviano i testi pronti, che si cambiano con **☰**: {CALL}, {RST} e {NAME} vengono dal Nuovo QSO; {MYCALL}, {MYNAME}, {MYQTH} e {MYGRID} dalle impostazioni di stazione. Se manca un dato, il programma lo dice e non trasmette.

La trasmissione non parte fuori dal CW o fuori dalle bande radioamatoriali, si ferma se la radio lascia il CW, se esci dalla pagina, se avvii FT8, e comunque dopo tre minuti.

## RTTY: leggere e trasmettere dalla scheda audio

Con il pulsante **RTTY** della pagina SSB-CW-RTTY la pagina mostra: display della radio, comandi, Nuovo QSO (già in modo RTTY) e il riquadro **Lettura RTTY**. È RTTY radioamatoriale: 45,45 baud, shift di 170 Hz, alfabeto Baudot.

**Modo della radio.** Con la Yaesu puoi lavorare in **RTTY-L** o **RTTY-U** (la radio filtra e genera i toni da sola, in FSK) oppure in **DATA-U** (i toni li genera la scheda audio, in AFSK). I tasti di banda della scheda vanno in RTTY-L; in ☰ puoi farli andare in DATA-U. In RTTY-L e RTTY-U il centro si mette da solo sui toni della radio: mark a 2125 Hz (si cambia in ☰, «Mark Hz») e space sopra, in RTTY-L come in RTTY-U (RTTY-U inverte solo il segnale in aria). Nel waterfall la frequenza della radio cade sul mark, come sul display della Yaesu.

**Velocità e shift.** Nel riquadro di lettura scegli velocità e shift del segnale: **45,45 Bd · 170 Hz** per i radioamatori, **50 Bd · 450 Hz** per i bollettini meteo del DWD tedesco (per esempio 10,1008 MHz in RTTY-U), e altri valori usati da stazioni di servizio (50 Bd con 85, 170 o 425 Hz, 75 Bd e 100 Bd con 850 Hz). Il livello dei due toni viene corretto da solo, così si legge anche quando il filtro della radio ne attenua uno. In FSK lo shift trasmesso è quello del menu della radio.

**Leggere.** Metti la radio in RTTY-L (il tasto della banda lo fa da solo) e premi **Avvia la ricezione**. Clicca sul waterfall vicino a uno dei due toni di un segnale: il programma trova la coppia mark/space, segnata con **M** e **S**. **AFC** segue piccoli spostamenti. **Inverti** scambia mark e space, se un segnale forte esce incomprensibile; in LSB lo scambio è già automatico. Lo **Squelch** nasconde i caratteri quando il segnale è troppo debole rispetto al rumore. Clic su un nominativo: va nel Nuovo QSO; clic su un rapporto: va in RST ricevuto.

**Trasmettere in RTTY-L/RTTY-U (FSK).** In ☰ scegli la **Porta COM FSK** (di solito la «Standard», la stessa del tasto CW) e la **Linea** (RTS o DTR); nel menu RTTY della radio imposta **RTTY SHIFT PORT** sulla stessa linea. La trasmissione parte dal CAT. Se ti leggono invertito, usa **Inverti FSK** o la polarità TX della radio.

**Trasmettere in DATA-U (AFSK).** Uscita audio, PTT e livello sono quelli della scheda FT8-FT4-FT2. Scrivi il testo e premi **Invio** (**Maiusc+Invio** va a capo), oppure usa i tasti **F1-F12**, che si cambiano con **☰**: {CALL}, {RST}, {NAME} dal Nuovo QSO, {MYCALL}, {MYNAME}, {MYQTH}, {MYGRID} dalle impostazioni, {NR} è il numero progressivo. Il testo trasmesso compare man mano. **Esc** o **Ferma** interrompono subito. Non si trasmette fuori dalle bande radioamatoriali, né con la radio in un modo diverso da RTTY-L/RTTY-U, DATA-U/USB o DATA-L/LSB; in FSK si ferma se la radio lascia il modo RTTY.

## SSTV: ricevere e trasmettere immagini

La scheda **SSTV** in Stazione ha il display della radio, i comandi, il riquadro **SSTV ricevute** (immagine in arrivo e galleria) e, al posto del Nuovo QSO, il riquadro **SSTV da trasmettere**. Modi: Martin 1 e 2, Scottie 1, 2 e DX, Robot 36 e 72, PD 90, 120, 180 e 240.

**Frequenze.** I tasti di banda vanno sulle frequenze di chiamata SSTV: 1,890, 3,735 e 7,043 MHz in LSB; 10,132, 14,230 (la più attiva), 21,340, 24,975 e 28,680 MHz in USB. Dopo il primo contatto ci si sposta su una frequenza libera della parte fonia.

**Ricevere.** Premi **Avvia la ricezione**. Un'immagine parte da sola quando arriva la sua intestazione (VIS): il modo si riconosce da sé, l'immagine si disegna riga per riga e si raddrizza da sola seguendo i sincronismi, anche se le schede audio dei due PC vanno a velocità un po' diverse. **Ferma** interrompe e tiene la parte arrivata. Le immagini finiscono in **Ultime ricevute** e restano come PNG nella cartella sstv dei dati (le ultime 500); un clic ne apre una grande, con **Salva…**, **Elimina** e **Rispondi con questa** (diventa lo sfondo dell'immagine da trasmettere). Senza intestazione VIS (immagine presa a metà) la ricezione non parte.

**Trasmettere.** Scegli il **Modo**, un'**Immagine…** dal PC (si adatta da sola alla misura del modo) oppure le **Barre** di colore, e i due testi, in alto e in basso: {MYCALL}, {CALL}, {RST}, {NAME}, {MYNAME}, {MYQTH} e {MYGRID} prendono i valori dal Nuovo QSO e dalle impostazioni. **Trasmetti** manda l'immagine, la barra rossa mostra quanto manca; **Esc** o **Ferma** interrompono subito. Uscita audio, PTT e livello sono quelli della scheda FT8-FT4-FT2; la radio va in USB o LSB (anche DATA-U/DATA-L). Le immagini trasmesse restano in sstv\inviate. Un'immagine dura da 37 secondi (Robot 36) a quasi 4 minuti e mezzo (Scottie DX): controlla che la radio regga la trasmissione continua alla potenza scelta.

## DXpedition, cluster e avvisi

- **On Air**: le DXpedition ascoltate adesso dai cluster. Dopo 15 minuti senza spot una stazione scende sotto la riga «Oltre 15 minuti fa». Con **Mostra tutti gli spot** vedi anche le altre stazioni.
- **Attive ora** e **Pianificate**: le DXpedition in corso, con i giorni che restano, e il calendario delle prossime. Gli elenchi vengono da DXZone, 425 DX News, NG3K e DX-World e si rileggono ogni 30 minuti; senza internet vale l'ultima copia.
- Un clic su una riga apre i dettagli: date, bande, modi, QSL, che cosa hai già a log, distanza e azimut, ultimi spot, mappa della rotta. La **stella** la mette tra le preferite.
- **Mappa DXpedition**: in rosso quelle in aria, in verde le attive, in azzurro le pianificate.
- **DX Cluster**: tutti gli spot, con filtri per banda, modo, frequenza e novità. Puoi usare più nodi insieme (Impostazioni → DX e avvisi); DxStation si ricollega da solo. Se nessun nodo risponde usa gli spot di DXSummit. Ai nodi viene inviato solo il tuo nominativo. **Doppio clic** su uno spot: la radio va sulla frequenza e nel modo della stazione (CW, LSB o USB, DATA-U per FT8, FT4 e FT2) e si apre il nuovo QSO già compilato.
- **Avvisi**: quando una DXpedition va in aria compare una notifica di Windows, con un suono. Scegli bande, modi, solo preferite e il suono in **Impostazioni → DX e avvisi**.
- In **Impostazioni → Programma e copie** puoi avviare DxStation con Windows e tenerlo attivo vicino all'orologio quando chiudi la finestra. Chiudendo la finestra la trasmissione si ferma sempre.

## Contest

La pagina **DX e contest → Contest** serve durante la gara. Scegli il contest dall'elenco (CQ WW, CQ WPX, CQ 160, ARI DX, Sezioni ARI, 40/80, IARU HF, ARRL DX, ARRL 10 m, Russian DX, RSGB IOTA, All Asian, VHF/UHF, Italian Activity) oppure **Un contest fuori elenco**, dove indichi tu punti e moltiplicatori. Controlla nome, periodo e scambio, poi **Comincia**.

**Registrare un QSO**

1. Scrivi il nominativo. Subito vedi se è **DOPPIO**, se porta un **moltiplicatore nuovo**, quanti punti vale, paese e azimut. Sotto compaiono i nominativi già a log che contengono quelle lettere.
2. Passa allo scambio con `Spazio`. Se si può prevedere (zona, provincia di un QSO precedente) è già scritto: controllalo sempre con quello che ascolti.
3. `Invio` registra. Se lo scambio non è valido o la stazione è un doppio non registra: un secondo `Invio`, o `Ctrl+Invio`, registra comunque.

**In CW** (serve il tasto CW configurato nella pagina SSB-CW-RTTY) `Invio` **trasmette** anche il testo giusto:

- **RUN**, quando chiami tu: a campo vuoto manda CQ; con il nominativo manda lo scambio; con lo scambio ricevuto manda TU e registra.
- **S&P**, quando cerchi: prima manda il tuo nominativo, poi lo scambio e registra.
- `F1`-`F12` mandano i singoli testi, che cambi con **Testi F1-F12**. `Esc` ferma la trasmissione; se non stai trasmettendo pulisce i campi.
- Per non trasmettere con Invio togli la spunta in **Dati del contest**.

In fonia parli tu: il programma non trasmette nulla.

**Il resto della pagina**

- **Punteggio stimato**, QSO, moltiplicatori, ritmo orario e tempo rimasto. Il riepilogo è diviso per banda.
- **Mappa della banda**: gli spot del cluster degli ultimi 30 minuti, con quelli già fatti in grigio e i nuovi moltiplicatori in fucsia. Un clic porta lì la radio e scrive il nominativo.
- **Moltiplicatori**: quelli presi e, per zone, province e stati, quelli che mancano.
- Una **frequenza in kHz** scritta nel campo del nominativo sposta la radio.
- ✎ corregge un QSO, ✕ lo elimina: il punteggio si rifà da solo. In giallo quelli con uno scambio da controllare.
- **Cabrillo** e **ADIF** creano i file del solo contest. Il file Cabrillo non viene inviato: lo carichi tu sul sito dell'organizzatore.

**Limiti**: il punteggio è una stima, quello ufficiale lo calcola l'organizzatore. Le regole possono cambiare ogni anno: **leggi sempre il regolamento**. Nei contest VHF non ci sono i bonus e manca il formato EDI. Non ci sono due radio insieme (SO2R), più computer in rete, né messaggi vocali; RTTY si registra ma non si trasmette da qui.

## Livestream

In **DX e contest → Livestream** scrivi un nominativo, o scegli una delle stazioni **in diretta su Club Log**, e premi **Apri**. A sinistra vedi la pagina di livestream di Club Log: ultimi QSO, bande, mappa e ritmo. A destra:

- **nel tuo log**: la griglia bande × fonia, CW e digitali, con arancione = collegato e verde = confermato, e i tuoi ultimi QSO con quella stazione
- **Spot del cluster** di quella stazione: doppio clic per portare la radio sulla frequenza e preparare il QSO

La pagina e i dati sono di clublog.org: servono internet e una stazione che carica il log in diretta su Club Log. Il nominativo scelto resta per la volta dopo.

## Calendario contest

Calendario dei contest italiani, europei e mondiali, con filtri per area, modo e banda e il collegamento al regolamento. Gli orari della settimana vengono dal WA7BNM Contest Calendar; gli altri sono calcolati dalle regole abituali di ogni contest: **controlla sempre il regolamento**.

## Diplomi

La pagina **Diplomi** mostra tutti i diplomi che Log4OM riconosce nel tuo log, collegati e confermati. Premi un diploma per vedere i riferimenti, le bande, le conferme e i nominativi.

- **Calcolati da soli, anche nei QSO nuovi**: DXCC, DXCC con QSL cartacea, WAZ, zone ITU, WAC, WPX, VUCC, FFMA, WAS, contee USA (USA-CA), WUST, WAE, IARU Regione 1, CDM, CCC, CQ Marathon, WAIP, WAJA, JCC, ELK, e IOTA, SOTA, POTA e WWFF quando il QSO ha il loro campo. Dove serve la provincia, lo stato o la contea, il QSO deve averli.
- **Da indicare a mano**: castelli (WCA), fari, isole italiane, distretti polacchi, comuni norvegesi e simili non si ricavano dal nominativo. Scrivi il riferimento in **Log → Modifica → Diplomi**, per esempio `WCA:I-00001`.
- I riferimenti già scritti da Log4OM non vengono cambiati. Quelli calcolati si aggiornano se correggi il QSO.
- **Mappe dei diplomi**: contee USA, province italiane, prefetture giapponesi, province cinesi, e isole, fari, laghi, vette e parchi.
- **CQ Marathon**: paesi e zone dell'anno.
- **QSL mancanti**: scegli un diploma (e se vuoi una banda) e vedi **i riferimenti collegati ma non confermati**, con i QSO che possono confermarli e lo stato su LoTW, eQSL, QRZ.com e QSL cartacea (✓ confermato, … inviato e in attesa, — non inviato). Basta una conferma per riferimento: il programma suggerisce dove conviene chiederla. I pulsanti in alto mettono in coda per LoTW, eQSL o QRZ.com i QSO non ancora inviati.

Sono un aiuto per seguire i progressi: per le richieste ufficiali valgono le regole di ciascun diploma.

## Aggiornare i dati del log

**Log → Aggiorna i dati** completa tutti i QSO con paese, zone, coordinate, distanza, prefisso e riferimenti dei diplomi. Prima salva una copia del log. I valori già presenti non vengono cambiati. Se vuoi puoi anche:

- scaricare le conferme da LoTW ed eQSL;
- cercare nome, città, locatore e contea su QRZ.com o HamQTH, una richiesta al secondo. Puoi interrompere quando vuoi: ciò che è già stato trovato resta.

## Inserire un QSO a mano

Apri **Nuovo QSO** (`Ctrl+N`). Scrivi il nominativo: a destra compaiono paese, zone, distanza, azimut e i collegamenti precedenti, con l'avviso se è un paese nuovo o un duplicato.

- Sotto compare la **scheda QRZ.com** della stazione: nome, indirizzo, locatore, zone, email, foto, se usa LoTW/eQSL/QSL cartacea e il collegamento alla sua pagina. Serve aver attivato la ricerca nominativi in Impostazioni (QRZ.com XML con abbonamento, oppure HamQTH gratuito, che mostra dati analoghi).
- `Tab` passa al campo successivo, `Invio` salva, `Esc` pulisce.
- Data e ora sono UTC e si aggiornano da sole; **Blocca ora** ferma l'ora di inizio.
- Banda, modo e frequenza restano quelli dell'ultimo QSO.

Nel **Log** (`Ctrl+L`) il doppio clic apre la modifica di un QSO; `Canc` lo elimina. Con **Importa ADIF** carichi il log di un altro programma. I QSO già presenti non si duplicano: se il file contiene dati che nel log mancano, vengono completati.

- **Tutti i campi**: DxStation conserva, mostra ed esporta tutti i campi ADIF del file, compresi quelli propri di Log4OM. La finestra **Modifica** li divide in Collegamento, Corrispondente, QSL e servizi, La mia stazione, Sole e contest, Altri campi.
- **QSL e servizi**: nei dettagli del QSO vedi inviata e ricevuta, con la data, per LoTW, eQSL e **QRZ.com**. Per QRZ.com «ricevuta» vuol dire che QRZ dichiara il QSO confermato dall'altra stazione. «Sì» = confermato, «No» = non confermato, «—» = non si sa ancora: succede con i QSO importati da altri programmi, che segnano solo se il QSO è stato **scaricato** da QRZ. Per saperlo premi **Scarica** in Sincronizzazione.
- **Colonna QSL** del log: **L** LoTW, **E** eQSL, **Q** QRZ.com, **C** Club Log, **P** QSL cartacea. La lettera è verde solo se il QSO è **confermato**. Per Club Log vuol dire che il QSO è anche nel log dell'altra stazione: lo sa dopo **Scarica** in Sincronizzazione.
- **QSL cartacea**: clic sulla **P** del QSO, scegli come è arrivata (Bureau, Diretta, Manager) e la data, poi **Segna ricevuta**. Per toglierla, **Non ricevuta**. Le conferme eQSL che altri programmi salvano come «QSL ricevuta via E» non contano come cartacee.
- **Colonne**: scegli quali campi vedere nell'elenco e in che ordine.
- **Cerca…** guarda anche in note, QTH, IOTA, POTA, SOTA, indirizzo, email, contea e QSL manager.
- I **QSO nuovi** prendono da soli i dati della tua stazione (Impostazioni → Stazione), distanza e coordinate, e flusso solare con indici A e K dal bollettino pubblico del NOAA. Quest'ultimo si può disattivare nella stessa pagina.
- **Anteprima**: un clic su una riga apre a destra tutti i dati del QSO e la scheda QRZ.com di quella stazione, con il pulsante per iniziare un nuovo QSO con lei.
- **Modifica multipla**: seleziona più righe con `Ctrl`+clic o `Maiusc`+clic e premi **Modifica**. Compili solo i campi da cambiare (banda, modo, potenza, commento, stato QSL…) e valgono per tutti i QSO selezionati.
- **Esporta…**: ADIF, CSV oppure **Cabrillo** per i contest. Per il Cabrillo indichi nome del contest, categoria e date; lo scambio usa i campi STX/SRX se presenti, altrimenti la zona CQ. Controlla sempre il file prima di inviarlo agli organizzatori.

## Profili di stazione

In **Impostazioni → Stazione** puoi creare più profili (es. Casa, Portatile, Contest), ognuno con nominativo, locatore, potenza, antenna e radio. **Nuovo profilo** parte da una copia dei dati attuali; il menu **Profilo** cambia quello attivo. I nuovi QSO prendono i dati del profilo attivo, che compare anche in alto accanto al nominativo.

## Servizi online

Si configurano in **Impostazioni**; lo stato e i comandi sono in **Sincronizzazione**. Password e chiavi sono cifrate da Windows e non vengono mai mostrate.

| Servizio | Cosa serve |
|---|---|
| **LoTW** | TQSL installato, con certificato e *Station Location* già creati. Scrivi il nome esatto della Station Location. Per scaricare le conferme servono utente e password del sito LoTW. |
| **QRZ.com Logbook** | La chiave API del tuo logbook (su QRZ.com: Logbook → Settings → API). Richiede un abbonamento QRZ. Carica i QSO e, con **Scarica da QRZ** nella pagina Sincronizzazione, scarica il logbook: i QSO che sono su QRZ ma non nel log vengono aggiunti, quelli già presenti vengono segnati come caricati, e di ognuno viene aggiornata la conferma dell'altra stazione. Ogni volta rilegge tutto il logbook, per non perdere le conferme arrivate dopo. |
| **Club Log** | Il **token API** personale: su clublog.org apri *Settings → API*, scrivi un nome e premi *Create token*, poi copia il codice che comincia con `cl_` (Club Log lo mostra una volta sola) nel campo **Token API** e premi **Prova connessione**. Email, password e app password non servono più: la vecchia interfaccia di Club Log rispondeva «403 Forbidden» ai programmi nuovi. I QSO partono fino a 100 per volta. Il nominativo deve essere un log del tuo account Club Log. |
| **eQSL.cc** | Utente e password, scritti come su eQSL con le stesse maiuscole, e il *QTH Nickname* (My Profile → QTH Profiles) se hai più profili. Le date del profilo devono comprendere i QSO. |
| **HRDLog.net** | Nominativo e codice di upload (te lo manda HRDLog.net per email). HRDLog.net permette solo di caricare: non offre lo scarico del log o delle conferme. |
| **Lookup nominativi** | HamQTH (gratuito) oppure QRZ.com XML (abbonamento): compila nome, QTH e locatore. |

Con **Carica ogni QSO in tempo reale** ogni nuovo QSO parte subito. Senza rete resta in coda e viene ritentato ogni 5 minuti. Se un servizio rifiuta le credenziali, DxStation si ferma per quel servizio finché non le correggi.

Se un servizio rifiuta **un solo QSO** (per esempio eQSL con «Bad Mode: DATA», o QRZ con una data fuori dal logbook), quel QSO resta in coda con il motivo e il nominativo, e gli altri partono lo stesso. La pagina Sincronizzazione indica quanti sono i **Rifiutati dal servizio**: correggi il QSO nel log e premi **Riprova la coda adesso**, oppure svuota la coda.

Dopo aver importato un log già caricato in passato, usa **Segna come già inviati** per non ricaricare tutto.

### Caricare e scaricare

Ogni servizio nella pagina **Sincronizzazione** ha **Carica i non inviati** e **Scarica conferme**:

| Servizio | Cosa fa «Scarica conferme» |
|---|---|
| **LoTW** | Le conferme LoTW arrivate dall'ultimo scarico. |
| **QRZ.com** | Tutto il logbook QRZ, ogni volta: aggiunge i QSO che mancano, segna quelli già caricati e aggiorna le conferme QRZ. |
| **eQSL** | Le cartoline ricevute nell'inbox. |
| **Club Log** | Segna come caricati i QSO che sono già su Club Log, segna le conferme LoTW che Club Log conosce e gli **abbinamenti** (il QSO è nel log dell'altra stazione, utile per le DXpedition e l'OQRS). Dice anche quanti QSO di Club Log non sono nel tuo log. |
| **HRDLog** | Non disponibile: HRDLog.net non lo permette. |

### Il modo «DATA»

Alcuni QSO importati da altri programmi hanno come modo **DATA**, che non è un modo ADIF: eQSL, QRZ e Club Log li rifiutano («Bad Mode: DATA»). All'invio DxStation li manda come **FT8**, **FT4** o **FT2** quando la frequenza è quella abituale di quel modo. Gli altri restano rifiutati: correggi il modo nel log e premi **Riprova la coda adesso**.

## Registro errori

**Altro → Registro errori** mostra gli errori del programma, dal più recente: caricamenti sui servizi online, radio, audio, ricevitore, comandi non riusciti e problemi dell'interfaccia. Le righe nuove arrivano da sole.

- Il menu in alto sceglie **Solo errori**, **Errori e avvisi** o **Tutto**; la casella cerca un testo, per esempio *Club Log* o *eQSL*.
- **Copia** mette negli appunti le righe mostrate, da incollare in un messaggio quando chiedi aiuto; **Salva…** le scrive in un file di testo; **Apri la cartella** mostra il file `dxstation.log`.

## Dove mi sentono (PSK Reporter)

Nella **Mappa** attiva il livello **Dove mi sentono (PSK Reporter)**: compaiono, con il bordo bianco e il colore della banda, le stazioni che hanno ricevuto il tuo segnale nell'ultima ora, e una linea tratteggiata verso la più lontana. In alto leggi quante stazioni ti sentono e la distanza massima; un clic su un punto mostra orario, banda, segnale in dB, distanza e azimut. I filtri di banda e di tempo della mappa valgono anche qui.

- I dati arrivano da pskreporter.info, a cui viene inviato il tuo nominativo: il livello è spento finché non lo attivi tu.
- Il servizio chiede di non essere interrogato più di una volta ogni 5 minuti, quindi l'aggiornamento avviene con quella cadenza.
- Compari su PSK Reporter solo se chi ti riceve invia i rapporti (WSJT-X e JTDX lo fanno, con «Enable PSK Reporter Spotting»), e un rapporto può impiegare qualche minuto ad arrivare.

## Inviare a PSK Reporter le stazioni che ricevi

**Impostazioni → Servizi online → Invia a PSK Reporter le stazioni che ricevo.** È spento finché non lo attivi. Vengono pubblicati nominativo, locatore, antenna e le stazioni decodificate da DxStation, con frequenza, modo e segnale. L'invio avviene circa ogni cinque minuti; la stessa stazione viene ripetuta al massimo una volta all'ora per banda. In basso leggi quante ne sono state inviate.

- Serve la frequenza giusta: con il CAT è automatica, altrimenti controlla quella scritta nella pagina FT8-FT4-FT2.
- Non attivarlo quando decodifichi registrazioni o un WebSDR: risulterebbero ricevute da casa tua.

Nella stessa scheda trovi:

- **Spot** singolo a DXSummit o al DX cluster, sempre con conferma;
- ADIF dei QSO verso un **server TCP** (DXKeeper, porta 52001) e un **server UDP secondario**;
- **server UDP principale** con decodifiche, stato e QSO per GridTracker, JTAlert e simili. La porta predefinita è la 2237: nell'altro programma imposta la stessa. Attivando **Accetta richieste** un altro programma può farti chiamare una stazione.

## Propagazione

La pagina **DX e contest → Propagazione** mostra, per ogni banda, **in quali ore UTC** si sentono le stazioni del paese che cerchi. Scrivi un nominativo o un prefisso (per esempio `VK9` o `JA1ABC`) o premi **Tutti i paesi**, e scegli gli ultimi 7, 30 o 90 giorni.

- I dati li raccoglie DxStation mentre è aperto: le stazioni FT8-FT4-FT2 ricevute da te, chi ti ha ricevuto secondo PSK Reporter (mappa «Dove mi sentono») e gli spot del cluster di chi ascolta **nel tuo continente**. Ogni stazione conta una volta per ora; le tue ricezioni e quelle di PSK Reporter valgono tre volte uno spot.
- Più una casella è scura, più stazioni si sono sentite; il bordo ambra segna le ore migliori di ogni banda, la riga azzurra l'ora attuale.
- Dopo l'installazione servono alcuni giorni di dati perché il grafico sia utile. Dice dove si è sentito qualcosa, non garantisce il collegamento.

## Copia di sicurezza completa e ripristino

In **Impostazioni → Programma e copie → Copia di sicurezza completa e ripristino**:

- **Crea copia completa adesso** salva in un file ZIP log, impostazioni, password e, se vuoi, le registrazioni dei QSO. Le copie stanno in `%APPDATA%\DxStation\backup` (le ultime 10, o quante scegli).
- **Copia automatica**: venti minuti dopo l'ultimo QSO della sessione, e alla chiusura del programma se il log è cambiato.
- **Cartella del cloud**: il programma trova da solo OneDrive, Google Drive per desktop e Dropbox; scegline una (o un'altra cartella) e ogni copia va anche lì, nella sottocartella `DxStation`. Il programma del cloud la carica su internet da solo. DxStation non si collega direttamente a Google o Microsoft.
- **Ripristina** (da una copia dell'elenco o da un file): il programma controlla la copia, si riavvia e rimette log e impostazioni com'erano. I dati di prima non si perdono: finiscono in `backup\prima-del-ripristino_…`.
- Le **password** salvate si leggono solo con lo stesso utente di Windows: ripristinando su un altro PC vanno riscritte in Impostazioni → Servizi online.

## Altre funzioni

- **Dashboard**: totali, ultimi 12 mesi, bande, modi e paesi; poi conferme per servizio, paesi DXCC per banda (confermati / collegati), continenti, l'anno in corso (QSO, paesi nuovi, giorno migliore) e i cinque DX più lontani dal tuo locatore.
- **Mappa**: stazioni ricevute, QSO del log (colore = banda), linea giorno/notte, griglia dei locatori, spot del cluster, confini delle **zone CQ** e **ITU**. Il livello **Paesi DXCC** mette un segno su ognuna delle 340 entità: verde confermata, giallo collegata, vuoto mancante (anche per singola banda). Un clic su un punto disegna il percorso dalla tua stazione.
- **Aggiornamenti**: DxStation controlla una volta al giorno se su GitHub (`iu2bnl/DxStation`) c'è una versione nuova e la installa solo se premi **Installa**.
- **Radio**: Yaesu via USB, Hamlib `rigctld` oppure **OmniRig** (Impostazioni → Radio).
- **Copie di sicurezza**: un file ADIF al giorno in `%APPDATA%\DxStation\backup` (ultime 14), oltre alla copia completa descritta sopra.
- **Tema** scuro o chiaro e **lingua** italiana o inglese in Impostazioni → Aspetto.
- **Zoom dell'interfaccia** in Impostazioni → Aspetto. Con **Automatico** (di partenza) sugli schermi piccoli, per esempio Full HD 1920×1080 con Windows al 125 o 150% o un portatile, la pagina si rimpicciolisce fino al 75%, così display, waterfall e riquadri ci stanno; sugli schermi bassi sparisce anche la riga di descrizione sotto il titolo. Puoi anche scegliere tu 100, 90, 85, 80 o 75%.
