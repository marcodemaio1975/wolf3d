# RetroRaycaster

## Struttura

- `RetroRaycaster.sln` raccoglie tre progetti C#. Core e test usano `net8.0`, Desktop usa `net8.0-windows` con Windows Forms.
- `src/RetroRaycaster.Core/` contiene la libreria autonoma.
- `src/RetroRaycaster.Desktop/` contiene l'eseguibile e fa riferimento a Core.
- `tests/RetroRaycaster.Core.Tests/` contiene i test xUnit di Core.
- `WOLFSRC/` conserva i sorgenti DOS come riferimento storico. Mantieni questa directory intatta.

## Verifica

Usa un SDK .NET 8 compatibile con `global.json`. Dalla radice del repository esegui gli stessi comandi del workflow GitHub Actions.

```sh
dotnet restore RetroRaycaster.sln
dotnet build RetroRaycaster.sln -c Release --no-restore
dotnet test RetroRaycaster.sln -c Release --no-build
```

## Manutenzione della documentazione tecnica

- All'inizio di ogni task consulta la [guida tecnica](docs/PORTING_TECNICO.md) e individua le sezioni coinvolte.
- Aggiorna la guida nella stessa PR quando il task modifica architettura, API documentate, algoritmi, comportamento del gioco, formati dati, controlli o procedure di build, test e publish.
- Prima di aprire la PR confronta la guida con il diff finale. Nel riepilogo indica le sezioni aggiornate oppure spiega brevemente perché il testo descrive già il risultato.
- Applica la stessa regola a bugfix e refactoring. Per un bugfix che ripristina un comportamento già documentato puoi citare la sezione e il test di regressione senza riscrivere il testo.

## Destinazione delle pull request

Crea ogni pull request all’interno del fork `marcodemaio1975/wolf3d`
con queste impostazioni:

- Base repository: `marcodemaio1975/wolf3d`
- Base branch: `master`
- Head repository: `marcodemaio1975/wolf3d`
- Compare branch: il branch del task, ad esempio `feature/software-renderer`

Prima di creare la PR, verifica che sia il repository di origine sia quello
di destinazione siano `marcodemaio1975/wolf3d`. Apri una PR verso
`id-Software/wolf3d` solo su mia richiesta esplicita.
