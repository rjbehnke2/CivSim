# CivSim

A human civilization simulator where the player shapes conditions and watches empires, technologies, and religions rise and fall from the bottom up.

The full design, decisions, progress, and open questions live in [docs/DESIGN.md](docs/DESIGN.md).

## Layout

| Folder | What it is |
|---|---|
| `Core/` | Engine-independent simulation library (netstandard2.1, C# 9). Also a Unity local package (`package.json` + `CivSim.Core.asmdef`). |
| `Core.Tests/` | Dependency-free test runner. |
| `docs/` | Design and progress document. |
| `Sim.Cli/` | *Planned:* headless batch runner for tuning. |
| `UnityProject/` | *Planned:* Unity viewer. |

## Running the tests

```
cd Core.Tests
dotnet run -c Release
```

## Using the core in Unity

Add this to `UnityProject/Packages/manifest.json`:

```json
"com.civsim.core": "file:../../Core"
```

Core build output goes to `bin~/` and `obj~/`, which Unity ignores.
