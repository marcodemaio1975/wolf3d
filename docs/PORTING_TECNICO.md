# RetroRaycaster · Guida tecnica

RetroRaycaster è una demo di esplorazione in prima persona. Per seguire un livello dal file alla finestra bastano tre punti di ingresso: `Program.LoadLevel` legge i dati da `Levels` sotto `AppContext.BaseDirectory`, `GridMap` conserva il mondo e `DemoForm` coordina simulazione e disegno. I livelli JSON e le texture generate dal programma permettono di giocare con i soli contenuti del progetto C#.

## Progetti e riferimento storico

La [solution](../RetroRaycaster.sln) comprende tre progetti. [Core](../src/RetroRaycaster.Core/RetroRaycaster.Core.csproj) è una libreria `net8.0` autonoma che carica dati da stream, aggiorna lo stato e scrive pixel in memoria. [Desktop](../src/RetroRaycaster.Desktop/RetroRaycaster.Desktop.csproj) è un `WinExe` Windows Forms per `net8.0-windows` che dipende da Core e gestisce file, tastiera, orologio e finestra. Anche i [test xUnit](../tests/RetroRaycaster.Core.Tests/RetroRaycaster.Core.Tests.csproj) dipendono solo da Core e girano su `net8.0`.

[WOLFSRC](../WOLFSRC) conserva la release DOS, esterna alla solution. I seguenti confronti indicano dove studiare lo stesso problema nelle due implementazioni.

| Sottosistema | Riferimento DOS | Scelta della demo C# |
| --- | --- | --- |
| Ciclo di gioco | [PlayLoop](../WOLFSRC/WL_PLAY.C) interroga i controlli, aggiorna porte e attori e richiama il disegno. | Eventi di tastiera e timer sul thread della finestra alimentano funzioni di Core con input e tempo espliciti. |
| Livelli | [SetupGameLevel](../WOLFSRC/WL_GAME.C) seleziona una mappa per episodio e numero e ne legge i piani. | Il manifest ordina i nomi dei file. Ogni JSON riunisce geometria, spawn e oggetti. |
| Porte | [DoorOpening](../WOLFSRC/WL_ACT1.C) aggiorna `doorposition` tra 0 e 0xffff in base ai tic. | Core conserva una frazione tra 0 e 1 e usa i secondi trascorsi. E inverte la corsa anche a metà apertura. |
| Grafica | [WL_DRAW.C](../WOLFSRC/WL_DRAW.C) organizza il disegno per colonne e il passaggio sugli oggetti visibili. | Un renderer gestito proietta muri e sprite in un array ARGB e conserva una profondità per colonna. |

## Avvio e ciclo di gioco

1. [Program.Main](../src/RetroRaycaster.Desktop/Program.cs) inizializza WinForms e legge il [manifest](../src/RetroRaycaster.Desktop/Levels/campaign.json) da `Levels` sotto `AppContext.BaseDirectory`. Al primo avvio apre direttamente la demo. Se il checkpoint identifica un livello successivo al primo, un dialogo mostra numero e nome del livello e offre «Continua» e «Nuova campagna». Chiudere il dialogo termina l’applicazione.
2. Nell’evento `Load`, [DemoForm](../src/RetroRaycaster.Desktop/DemoForm.cs) avvia la sessione con la scelta del giocatore. [Campaign.LoadLevel](../src/RetroRaycaster.Core/Campaign.cs) passa il nome selezionato dal manifest a `Program.LoadLevel`. Quest’ultimo apre il JSON e chiama [LevelLoader.Load](../src/RetroRaycaster.Core/LevelLoader.cs) con le texture mattone e metallo. La coppia restituita diventa la mappa e lo stato iniziale del giocatore nella finestra.
3. Dopo ogni caricamento riuscito la finestra svuota i tasti premuti, aggiorna l'indicatore, disegna il primo frame e avvia cronometro e timer. Durante il gioco `KeyDown` registra i tasti e con E inverte il movimento della prima porta raggiungibile. `KeyUp` rimuove il tasto. `WndProc` scarta i messaggi WM_KEYDOWN ripetuti controllando il bit 30 di lParam. Tenere premuti E o P produce una sola commutazione.
4. A ogni evento del timer (intervallo richiesto 16 ms), Desktop limita il tempo misurato a 0,05 s e ricava dai tasti premuti i tre assi di `MovementInput`. `GridMap.Tick` aggiorna prima le porte, poi il movimento. Ogni sensore valuta la nuova posizione prima del movimento della rispettiva pattuglia. Core aggiorna quindi l’esposizione, raccoglie le celle e verifica l’uscita. Entrare nel portale attivo, anche grazie all’ultima raccolta del tick, ha precedenza sull’allarme.
5. L’HUD aggiorna energia ed esito del livello. Durante il contatto mostra «Allerta» con la percentuale dei tre secondi trascorsi. La scritta scompare al primo tick senza contatto. Al completamento o al fallimento la finestra ferma timer e cronometro e disegna l’ultimo fotogramma. `RenderFrame` passa pixel e profondità a `SoftwareRenderer.Render`, poi richiede il ridisegno con `Invalidate()`. In `OnPaint`, GDI+ legge la bitmap sullo stesso array fissato in memoria e la centra nella finestra con proporzioni costanti e interpolazione nearest-neighbor.

**Pausa e focus.** Durante un livello in corso P alterna pausa e ripresa. L’evento `Deactivate` svuota i tasti e mette in pausa anche se si stava avanzando. Un’altra disattivazione lascia il gioco in pausa. Al ritorno alla finestra serve una nuova pressione di P. A ogni transizione la finestra svuota i tasti di movimento, che richiedono una nuova pressione. In pausa Esc chiude la finestra ed E e gli altri comandi di gioco vengono ignorati.

Entrando in pausa, Desktop ferma il timer e azzera il cronometro. L’HUD mostra «Pausa — P per riprendere» e `OnPaint` continua a disegnare la bitmap esistente anche durante un ridimensionamento. Senza chiamate a `GridMap.Tick`, posizione, porte, fase dei droni, esposizione, raccolta e uscita restano ferme. La ripresa riavvia il cronometro prima del timer, così il primo delta misura solo il tempo successivo a P. La pausa appartiene a `DemoForm`. Su `Completed` e `AlarmTriggered` sia P sia la perdita di focus conservano il messaggio finale e i comandi della campagna.

## Movimento e stato della partita

**Giocatore e collisioni.** La posizione e l'angolo sono i tre valori di `PlayerState` conservati da `DemoForm`. [PlayerMovement.Update](../src/RetroRaycaster.Core/PlayerMovement.cs) ruota prima di traslare, fino a π rad/s. Combina avanzamento e spostamento laterale limitando la velocità a 3 celle/s anche in diagonale. Il giocatore è un disco di raggio 0,2. Il movimento procede a passi lunghi al massimo un raggio, risolvendo prima X e poi Y contro celle solide e bordi della mappa. Lungo un muro resta possibile lo scorrimento tangenziale. [Test del movimento](../tests/RetroRaycaster.Core.Tests/PlayerMovementTests.cs)

**Porte.** [GridMap](../src/RetroRaycaster.Core/GridMap.cs) conserva il materiale 3 e crea una [SlidingDoor](../src/RetroRaycaster.Core/SlidingDoor.cs) chiusa per ogni `D`. Una corsa completa dura 0,75 s a velocità costante. E cambia la destinazione tra aperta e chiusa mantenendo la frazione corrente. `TryToggleDoor` segue lo sguardo fino all'ingresso del vano, entro 1,5 celle. Il primo muro blocca l'interazione. Il vano resta azionabile da entrambi i lati anche a pannello retratto.

Il pannello è centrato nella cella e spesso 1/8 di unità. Il loader conserva il formato JSON esistente. La mappa conta i muri adiacenti a nord e sud e quelli a est e ovest. Se prevale la coppia est–ovest il pannello scorre verso est, negli altri casi verso sud. La porta isolata di `demo.json` ricade nel pareggio. In `relay.json` i muri sopra e sotto la porta (6, 3) la orientano lungo Y e il pannello chiuso copre il passaggio da Y = 3 a Y = 4.

Con apertura `a` la parte esposta occupa l'intervallo locale da `a` a 1 lungo la corsa. A 1 scompare. Lo stesso rettangolo serve ai raggi, alla verifica dello spawn e al movimento del disco. Per ogni passo lungo un asse si calcola la sezione del disco che raggiunge il rettangolo, compresi gli spigoli. In chiusura il rettangolo cresce verso il giocatore e la sua forma proposta a fine tick comprende l'intera area spazzata. Se interseca il disco, la porta mantiene la posizione precedente e riprende ad aprirsi al tick successivo. [Test delle porte](../tests/RetroRaycaster.Core.Tests/DoorTests.cs)

**Oggetti e uscita.** `GridMap.Objects` espone gli sprite ancora presenti. `CollectEnergyCells` rimuove tutte le celle di energia nella casella del centro del giocatore, compatta gli oggetti e aggiorna il conteggio e l'indice del portale. `IsExitActive` richiede un'uscita e l'uguaglianza fra `CollectedEnergyCells` e `TotalEnergyCells`. Con zero celle il portale è acceso fin dal caricamento. Entrarci imposta `IsCompleted` una volta sola. Un livello privo di uscita resta esplorabile. [Test della raccolta](../tests/RetroRaycaster.Core.Tests/EnergyCellTests.cs) · [Test dell'uscita](../tests/RetroRaycaster.Core.Tests/LevelExitTests.cs)

**Drone di manutenzione.** Ogni sprite mobile conserva la propria [pattuglia](../src/RetroRaycaster.Core/DronePatrol.cs). La fase misura la distanza percorsa nel ciclo di andata e ritorno. A una cella al secondo, per un segmento lungo `L` la fase avanza di `dt` modulo `2L`. La distanza dall’origine è `min(fase, 2L − fase)`, anche quando un tick supera più estremità. Il drone parte in pattuglia. A ogni tick un sensore omnidirezionale verifica la visibilità del centro del giocatore entro sei celle, distanza limite inclusa. Se i centri coincidono il contatto è immediato. In allerta il drone resta fermo e conserva la fase. Alla perdita del contatto avanza già nello stesso tick, nel verso in cui stava viaggiando. La raccolta compatta insieme lo sprite, il suo stato e la sua pattuglia. Il drone resta attraversabile e il renderer usa la sua posizione aggiornata con la consueta occlusione per colonna. Al completamento la posizione resta ferma. Una nuova lettura del livello ricrea la fase a zero e il primo movimento punta alla seconda estremità. [Test del drone](../tests/RetroRaycaster.Core.Tests/PatrolDroneTests.cs)

**Esposizione e stato del livello.** `GridMap.ExposureSeconds` parte da zero. Se almeno un sensore ha rilevato il giocatore, il tick somma il delta una sola volta, anche con più droni in allerta o se cambia il drone che mantiene il contatto. Senza rilevamenti azzera il contatore. A tre secondi continui il contatore si ferma e il livello fallisce, salvo completamento nello stesso tick. `GridMap.Outcome` passa da `InProgress` a uno solo degli esiti definitivi, `Completed` o `AlarmTriggered`. I tick successivi lasciano ferma la simulazione.

**Campagna e riavvio.** Dopo entrambi gli esiti R rilegge il file corrente e azzera anche l’esposizione. Invio passa al livello successivo solo dopo il completamento e dall'ultimo torna al primo. La stessa `Campaign` conserva elenco e indice. Aggiorna l'indice solo dopo un caricamento riuscito. Ogni rilettura crea una nuova mappa e ripristina spawn, porte chiuse, oggetti, contatori e stato iniziale dell'uscita. La finestra riutilizza bitmap e buffer. [Test della sequenza, del riavvio e del caricamento fallito](../tests/RetroRaycaster.Core.Tests/CampaignTests.cs)

**Checkpoint di campagna.** Su Windows il file è `%LOCALAPPDATA%\RetroRaycaster\checkpoint.json`. Il formato corrente contiene la versione e il nome esatto usato dal manifest, per esempio `{"version":1,"level":"relay.json"}`. Core legge e scrive su stream. All’avvio cerca il nome nell’ordine corrente del manifest. Un file assente, illeggibile, con JSON corrotto, versione sconosciuta o livello rimosso fa partire il primo livello.

«Continua» ricarica dallo spawn il livello salvato, con porte, oggetti, pattuglie ed esposizione iniziali. R ricarica il livello corrente dopo un esito finale. P sospende e riprende la simulazione in memoria, conservando lo stato del fotogramma. Entrambi i tasti e l’allarme conservano il checkpoint.

[CampaignSession](../src/RetroRaycaster.Desktop/CampaignSession.cs) aggiorna il checkpoint quando Invio ha caricato con successo il livello successivo. Scrive e chiude un temporaneo nella stessa directory e poi lo sposta sul file di destinazione. Se il caricamento fallisce, l’indice e il checkpoint restano quelli precedenti. Se la scrittura o la sostituzione fallisce, il giocatore può proseguire nel livello appena caricato e l’HUD segnala il problema. «Nuova campagna» elimina il checkpoint dopo il caricamento del primo livello. Il completamento dell’ultimo livello lo elimina già sulla schermata finale.

## Motore grafico

**Dalla griglia al primo impatto.** Una cella misura un'unità. X cresce verso destra, Y verso il basso, la matrice si indicizza con `[y, x]`. L'angolo interno è in radianti, con zero verso est e π/2 verso sud. Il DDA di [GridMap.CastRay](../src/RetroRaycaster.Core/GridMap.cs) parte dalla cella contenente l'origine e confronta i parametri ai prossimi confini verticali e orizzontali. Attraversa il confine raggiunto per primo e ricalcola il parametro dall'origine. A parità avanza su entrambi gli assi, verifica la sola cella diagonale e assegna il lato verticale a un eventuale impatto. Nella cella di una porta, anche quando contiene l’origine, interseca gli intervalli di X e Y del rettangolo con il raggio. La prima faccia raggiunta determina lato e profondità. Se il raggio passa nel varco, il DDA prosegue. Uscendo dalla griglia restituisce `null`.

`RayHit.T` soddisfa `punto = origine + T × direzione`. In `HitsFirstWall`, da (1.5, 2.5) con direzione (2, 0) il primo muro è la cella (4, 2), lato verticale. Il raggio percorre 2,5 unità, ma `T = (4 − 1.5) / 2 = 1.25`. Con direzione (1, 0) lo stesso impatto ha `T = 2.5`. Il sensore passa a `CastRay` il vettore completo dal drone al giocatore, quindi il giocatore si trova a `T = 1`. Solo un impatto con `T < 1` interrompe il contatto. In una porta parzialmente aperta conta la parte di pannello che interseca questo segmento. [GridMapTests](../tests/RetroRaycaster.Core.Tests/GridMapTests.cs)

**Proiezione dei muri.** [SoftwareRenderer.Render](../src/RetroRaycaster.Core/SoftwareRenderer.cs) riempie cielo e pavimento, poi lancia un raggio per il centro di ogni colonna. Desktop usa 320 × 200 pixel e un campo visivo orizzontale di 70°. Al versore in avanti si somma una componente laterale proporzionale alla posizione sul piano di proiezione. La componente in avanti vale sempre uno, quindi per questi raggi `T` misura la profondità lungo l'asse della camera. Con focale `f = larghezza / (2 × tan(FOV / 2))`, un muro alto un'unità occupa `f / T` pixel centrati sull'orizzonte (camera a quota 0,5). Il renderer ritaglia la colonna al frame e a profondità zero la riempie interamente. [Test della proiezione](../tests/RetroRaycaster.Core.Tests/SoftwareRendererTests.cs)

**Campionamento.** Il materiale seleziona una [WallTexture](../src/RetroRaycaster.Core/WallTexture.cs) di texel ARGB. La frazione della coordinata lungo la faccia (Y su un lato verticale, X su uno orizzontale) determina la colonna della texture. Sulle facce che scorrono lungo questa coordinata il renderer sottrae la frazione di apertura prima del campionamento, così anche la maniglia si sposta con il legno. Il verso del raggio determina se invertirla. La riga deriva dal centro del pixel rispetto all'altezza proiettata prima del ritaglio: avvicinandosi al muro si vede la fascia centrale della texture. Le facce orizzontali hanno i canali RGB dimezzati. Le mappe booleane usano un colore uniforme per orientamento. [Test delle texture](../tests/RetroRaycaster.Core.Tests/TexturedWallTests.cs)

**Sprite e occlusione.** Il renderer registra in `wallDepths[x]` la profondità della prima superficie colpita (pannello incluso) o infinito in assenza di impatto. Proietta gli [sprite](../src/RetroRaycaster.Core/WorldSprite.cs) davanti alla camera come rettangoli rivolti all'osservatore, appoggiati al pavimento. Li disegna dal più lontano al più vicino. Per ciascuna colonna salta lo sprite se la sua profondità è maggiore o uguale a quella del muro. Un bordo può quindi nascondere solo parte di una lampada. I texel con alfa zero lasciano visibile quanto già disegnato. Per tutti i `patrolDrone` il renderer usa due texture procedurali preparate una sola volta e condivise. La variante di allerta mostra una spia rossa sopra la scocca e bande scure sui rotori. [Test di occlusione e trasparenza](../tests/RetroRaycaster.Core.Tests/WorldSpriteTests.cs)

## Livelli JSON e publish

[campaign.json](../src/RetroRaycaster.Desktop/Levels/campaign.json) elenca in ordine i nomi da caricare in `levels`, un array non vuoto. In [demo.json](../src/RetroRaycaster.Desktop/Levels/demo.json) le stringhe di `rows` sono righe dall'alto in basso, tutte della stessa lunghezza. Il loader traduce `.` in pavimento (0), `B` in mattone (1), `M` in metallo (2) e `D` in porta chiusa (3). Le stringhe di `rows` hanno uguale lunghezza e descrivono la griglia dalla prima riga in alto fino al bordo inferiore. Desktop genera [mattone e metallo](../src/RetroRaycaster.Desktop/DemoTextures.cs), Core genera la texture della porta.

Lo `spawn` della demo è (2.5, 3.5), al centro della cella (2, 3). `angleDegrees` vale zero e la porta si trova due colonne a est. Il loader converte i gradi in radianti e verifica che l'intero disco entri nello spazio libero. Ogni elemento dell'array opzionale `objects` richiede un tipo e coordinate finite su pavimento. [relay.json](../src/RetroRaycaster.Desktop/Levels/relay.json) contiene due `signalLamp` decorative, tre `energyCell` raccoglibili, un drone di manutenzione e un `levelExit`. È ammessa al massimo un'uscita. [Test di validazione del livello](../tests/RetroRaycaster.Core.Tests/LevelLoaderTests.cs)

Per inserire una pattuglia, aggiungi un elemento opzionale a `objects`. Questo è il percorso di `relay.json`.

```json
{ "type": "patrolDrone", "x": 7.5, "y": 3.5, "endX": 11.5, "endY": 3.5 }
```

Le due estremità devono essere centri di celle distinte sulla stessa riga o colonna, in entrambi i versi. Ogni cella del segmento, estremità comprese, deve essere pavimento (`.`). Muri e porte interrompono il percorso. Altri sprite possono condividere il pavimento con il drone.

Per aggiungere un terzo livello, crea `src/RetroRaycaster.Desktop/Levels/tower.json`. In questo corridoio basta avanzare verso est per raccogliere la cella e poi raggiungere il portale.

```json
{
  "rows": ["BBBBB", "B...B", "BBBBB"],
  "spawn": { "x": 1.5, "y": 1.5, "angleDegrees": 0 },
  "objects": [
    { "type": "energyCell", "x": 2.5, "y": 1.5 },
    { "type": "levelExit", "x": 3.5, "y": 1.5 }
  ]
}
```

Aggiorna il manifest nella stessa directory.

```json
{ "levels": ["demo.json", "relay.json", "tower.json"] }
```

Dalla radice esegui il publish e controlla la directory dei dati.

```powershell
dotnet publish src/RetroRaycaster.Desktop/RetroRaycaster.Desktop.csproj -c Release --no-restore
Get-ChildItem src/RetroRaycaster.Desktop/bin/Release/net8.0-windows/publish/Levels
```

La regola `Levels/*.json` del progetto Desktop copia i file sia in build sia in publish con `PreserveNewest`. Con l'esempio, accanto all'eseguibile troverai in `Levels` il manifest aggiornato e tutti e tre i livelli.

## Build, test e debug

Usa un SDK .NET 8 compatibile con [global.json](../global.json). Dalla radice esegui in ordine i [comandi di restore, build Release e test](../AGENTS.md#verifica), gli stessi del [workflow CI](../.github/workflows/dotnet.yml). La CI compila su Ubuntu grazie a `EnableWindowsTargeting` nel progetto Desktop. I test esercitano Core direttamente, anche confrontando singoli pixel e profondità. La presentazione GDI+ e gli eventi della finestra si provano su Windows.

Per il debug con F5 in Visual Studio 2022 segui la [procedura del README](../README.rst#retroraycaster-desktop-demo), che indica il workload, il progetto di avvio e i controlli. Metti un breakpoint in `Program.LoadLevel` per vedere il nome scelto dalla campagna o in `RenderFrame` per confrontare `wallDepths` prima e dopo l'apertura della porta.

**Prove interattive su Windows**

Su Windows si può eseguire anche la [prova automatizzata della finestra](../tests/RetroRaycaster.Desktop.PauseTests/Program.cs) dalla radice con `dotnet run -c Release --project tests/RetroRaycaster.Desktop.PauseTests`. Invia messaggi di tastiera e attivazione alla finestra, confronta il fotogramma e verifica l’HUD durante il gioco e dopo entrambi gli esiti.

Lo stesso comando verifica il ciclo di vita del checkpoint in una directory temporanea, inclusi un livello mancante e un file bloccato durante la sostituzione. I test xUnit di `Campaign` esercitano la selezione con manifest e checkpoint in memoria.

1. Avvia la demo e ridimensiona la finestra. Il frame deve restare centrato e conservare le proporzioni. Premi E e osserva la maniglia scorrere e la lampada apparire nel varco. Rilascia e ripremi E a metà corsa per invertire il movimento. Riapri e avanza vicino al bordo libero per attraversare appena passa il disco. Fermati al centro della soglia e premi E a porta aperta per osservare la riapertura quando il pannello raggiunge il giocatore. Libera la soglia e richiudi dall'altro lato.
2. Raccogli le due celle di `demo.json`. Controlla il contatore, il cambio di colore del portale e il messaggio di completamento entrando nella casella (2, 7). Premi R e verifica posizione iniziale, energia 0/2 e porta chiusa.
3. Completa di nuovo il livello e premi Invio. Il secondo livello parte con energia 0/3. Raccogli la cella davanti alla porta, apri la porta e resta in vista del drone. Verifica che Allerta salga, poi riparati dietro il muro prima del 100%. L’indicatore deve sparire e ripartire da zero al contatto successivo.
4. Resta esposto per tre secondi. Verifica il fotogramma fermo e il messaggio «Allarme scattato — R per riprovare, Esc per uscire». Premi Invio e verifica che la schermata resti ferma. Premi R e controlla spawn, energia 0/3, porta chiusa e pattuglia ripartita. Completa il livello e premi Invio per tornare al primo. Esc chiude la finestra.
5. Premi P mentre una porta si apre, tienilo premuto e ridimensiona la finestra. Controlla il messaggio di pausa e la posizione del pannello. Fai Alt+Tab e torna alla finestra, poi rilascia e ripremi P. La porta deve proseguire da dove si era fermata. Ripeti Alt+Tab mentre avanzi, rilascia W fuori dalla finestra e verifica che alla ripresa il giocatore resti fermo.
