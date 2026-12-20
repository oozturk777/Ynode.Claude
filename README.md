# Ynode.Claude

A UCI chess engine written in C# (.NET 8).

Author: Orhan Öztürk, supported by Claude.

## Status

Version **0003**. See [CHANGELOG.md](CHANGELOG.md) for what each version contains,
and the [Releases](../../releases) page for each version's test result against the previous one.
Every new version is accepted only after an Elo test against the previous one.

- Bitboards with magic bitboard sliders, make/unmake, incremental Zobrist hashing
- Pseudo-legal move generation, verified with perft
- Iterative deepening alpha-beta search with quiescence search and time control
- Transposition table and repetition detection
- Hand-made evaluation: material + rule-based piece-square tables

## Using the engine

Download `Ynode.Claude.exe` from the [Releases](../../releases) page and add it to a chess GUI
(Arena, Cute Chess, BanksiaGUI, ...) as a **UCI** engine.

Requires the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64).

UCI option: `Hash` (MB, default 16).

Besides the standard UCI commands the engine understands these debug commands:

| Command         | Effect                                                      |
|-----------------|-------------------------------------------------------------|
| `d`             | print the current position and its FEN                      |
| `perft N`       | count leaf nodes to depth N, per move                       |
| `bench [depth]` | search fixed positions (default depth 5), print total nodes |

## Building

Open `Ynode.Claude.sln` in Visual Studio 2022 and build in **Release**, or:

```
dotnet publish Ynode.Claude -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

Started from a console it opens a small window; started by a GUI (input redirected) it speaks UCI.

## License

GNU General Public License v3.0, see [LICENSE.txt](LICENSE.txt).

## Versions

Versions are numbered 0001, 0002, ... The same number is used for the git tag and release
(`Ynode.Claude_0001`) and the UCI name (`id name Ynode.Claude 0001`).
