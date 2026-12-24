# CivSim

A human civilization simulator where the player shapes conditions and watches empires, technologies, and religions rise and fall from the bottom up.

The full design, decisions, progress, and open questions live in [docs/DESIGN.md](docs/DESIGN.md).

## Layout

| Folder | What it is |
|---|---|
| `Core/` | Engine-independent simulation library (netstandard2.1, C# 9). Also a Unity local package (`package.json` + `CivSim.Core.asmdef`). |
| `Core.Tests/` | Dependency-free test runner. |
| `docs/` | Design and progress document. |
| `Sim.Cli/` | Headless runner: `civsim run`, `batch` (outcome distributions across seeds), `people` (biographies and causal chains), `analyze` (balance report: demography, event tolls, causes, variety), `fuzz` (random and hostile play, looking for hangs, crashes and broken worlds). |
| `UnityProject/` | Unity 6000.7.1f1 project (URP) that references `Core/` as a local package. Viewer not built yet. |

## Running the tests

Needs the .NET 10 SDK (installed here in `~/.dotnet`; use `~/.dotnet/dotnet` if it is not on your PATH).

```
cd Core.Tests
dotnet run -c Release
```

## Testing the game

```
tools/check.sh            # every automatic test; `quick` for the short round
tools/play.py build       # then start, do "look" "click New game", stop: play a real build move by move
```

The `gameplay-tester` agent (`.claude/agents/`) plays the game with `tools/play.py`, fixes plain bugs and reports the rest. Its ledger and reports are in `docs/qa/`.

## Running the simulation headless

```
cd Sim.Cli
dotnet run -c Release -- run --seed 1 --years 300 --chronicle 20
dotnet run -c Release -- batch --seeds 100 --years 300 --csv batch.csv
dotnet run -c Release -- people --seed 1 --count 5
dotnet run -c Release -- analyze --seeds 30
```

## Using the core in Unity

`UnityProject/Packages/manifest.json` already references the core:

```json
"com.civsim.core": "file:../../Core"
```

Core build output goes to `bin~/` and `obj~/`, which Unity ignores. Unity writes `.meta` files into `Core/`; commit them.

To confirm the core compiles and runs in Unity, open the project and choose **CivSim > Run Core Smoke Test**, or run it headless (see docs/DESIGN.md, section 5.1).
