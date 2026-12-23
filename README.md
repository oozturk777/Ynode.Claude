# Ynode.Claude

A UCI chess engine written in C# (.NET 8).

Author: Orhan Öztürk, supported by Claude.

## Status

Version **0006**. See [CHANGELOG.md](CHANGELOG.md) for what each version contains,
and the [Releases](../../releases) page for each version's test result against the previous one.
Every new version is accepted only after an Elo test against the previous one.

**Board and moves**
- Bitboards with magic bitboard sliders, make/unmake, incremental Zobrist hashing
- Pseudo-legal move generation (noisy and quiet moves separately), verified with perft
- Single-move checks (`IsPseudoLegal`) for TT moves and killers, cross-checked against the generator

**Search**
- Iterative deepening, alpha-beta (negamax, fail-soft), quiescence search
- Check extension, fifty-move rule, repetition detection (game history + search path)
- Transposition table: 1 MB – 64 GB, lock-free entries ready for several threads
- Aspiration windows (from depth 4, ±25, widened on fail low / high)
- Null move pruning (R = 3)
- Late move reductions (logarithmic table, zero-window search with full re-search)
- Shallow-node pruning: reverse futility, futility, late move pruning, SEE pruning
- Static exchange evaluation (SEE), cross-checked against a brute-force exchange search
- A stopped iteration still counts: a root move proven better than the previous best is played

**Move ordering**
- Staged move generation: TT move → PV move → good captures (MVV-LVA, SEE >= 0) → killers →
  quiet moves → losing captures
- Quiescence skips losing captures (SEE < 0)
- Killer moves (two per ply) and quiet history

**Evaluation**
- Hand-made: material + rule-based piece-square tables, blended by game phase

**Time control**
- movetime, wtime/btime/winc/binc/movestogo, infinite

**Strength** (each version tested against the previous one, 5 s + 0.5 s)

| Version | vs previous | Elo |
|---|---|---|
| 0006 | 0005 | +35 ± 45 |
| 0005 | 0004 | +147 ± 79 |
| 0004 | 0003 | +134 ± 43 |
| 0003 | 0002 | +176 ± 62 |
| 0002 | 0001 | +195 ± 69 |
| 0001 | material only | +52 ± 68 |

**Planned next**: principal variation search, history malus, countermoves and continuation
histories, quiescence TT probes, finer late move reductions; later a stronger evaluation and an
own NNUE trained on the engine's own games.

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

## Release notes

All versions, newest first. The same text is on each version's [release](../../releases) page.

### Ynode.Claude 0006

Static exchange evaluation (SEE).

#### Changes
- `SEE` class: the material result of the exchange on a move's target square, least valuable
  attacker first, x-rays included; promotions and en passant of the move itself; the king only
  captures when it cannot be taken back. Cross-checked against a brute-force exchange search on
  10 million moves (0 differences)
- Move ordering: captures and promotions that lose material (SEE < 0) are tried after the quiet moves
- Quiescence: losing captures are skipped when not in check
- SEE pruning: in a shallow node (depth <= 8, not the root, not in check, never the first move)
  a move that does not give check is skipped if its SEE is below −100 per ply (quiet moves)
  or −20 per ply² (captures)
- Captures of a piece worth at least the capturer skip the SEE computation (never < 0)
- `Pos.AttackersTo`: attackers of a square for a given occupancy
- Bench: 89534 (0005: 254051)

#### Test vs 0005

| | |
|---|---|
| Games | 149 |
| Result (W – L – D) | 56 – 41 – 52 |
| Score | 55.0 % |
| Elo | +35 ± 45 |
| Time forfeits | 1 (lost by 0005) |
| Time control | 5 s + 0.5 s, Hash 32 MB, Karpov.pgn openings |
| SPRT (0, 15) | not decided, LLR 0.79 (bounds ±2.94); stopped at the cut-off agreed in advance |

The test machine shut down from overheating three times, so the match was run four times.
The three cut-short runs (141 games, 53 – 45 – 43) point the same way: all 290 games together
give 109 – 86 – 95, about +28 Elo.

---

### Ynode.Claude 0005

Reverse futility, futility and late move pruning.

#### Changes
- Reverse futility pruning: in a shallow node (depth <= 6) far above beta
  (static eval − 80 per ply ≥ beta), return without searching
- Futility pruning: in a shallow node (depth <= 3) far below alpha
  (static eval + 100 + 100 per ply ≤ alpha), quiet moves that do not give check are skipped
- Late move pruning: in a shallow node (depth <= 3) only the first 3 + depth² quiet moves are searched
- None of them on the PV or in check; the static evaluation is computed once per node
- A stopped iteration is not thrown away: a root move searched to the end that beat
  the previous best (or failed high) is played
- Bench: 254051

#### Test vs 0004

| | |
|---|---|
| Games | 55 |
| Result (W – L – D) | 29 – 7 – 19 |
| Score | 70.0 % |
| Elo | +147 ± 79 |
| Time forfeits | none |
| Time control | 5 s + 0.5 s, Hash 32 MB, Karpov.pgn openings |
| SPRT (0, 30) | H1 accepted, LLR 2.97 (bounds ±2.94) |

---

### Ynode.Claude 0004

Aspiration windows and late move reductions.

#### Changes
- Aspiration windows: from depth 4, ±25 around the last score, doubled on a fail low / high,
  full window past 1000; not around mate scores
- Late move reductions (`LMR` class): logarithmic table, one ply less in PV nodes; quiet,
  non-killer moves after the first 3 (4 in PV nodes), from depth 3, not in check and not giving check;
  reduced zero-window search, full re-search if it beats alpha
- `MakeMove` takes an illegal move back itself and returns false; new `IsLegal`
- Same time, deeper search: about 2–3 plies more than 0003 (startpos depth 8 → 11 in 3 s)
- Known weakness: null move in zugzwang positions (e.g. Morphy's mate in 2, 1.Ra6!) is now missed
- Bench: 304566

#### Test vs 0003

| | |
|---|---|
| Games | 210 |
| Result (W – L – D) | 118 – 41 – 51 |
| Score | 68.3 % |
| Elo | +134 ± 43 |
| Time forfeits | 1 (lost by 0003) |
| Time control | 5 s + 0.5 s, Hash 32 MB, Karpov.pgn openings |
| SPRT (0, 10) | H1 accepted, LLR 2.98 (bounds ±2.94) |

---

### Ynode.Claude 0003

Null move pruning, staged move generation, killer moves and history heuristic.

#### Changes
- Null move pruning (R = 3, from depth 3; not in check or without pieces, not twice in a row)
- Staged move generation (`MovePicker`): TT move → PV move → captures (MVV-LVA) → killers → quiet moves by history
- TT moves and killers are checked with `IsPseudoLegal` before they are played
  (cross-checked against the move generator on 82,339 positions)
- Killer moves (two per ply) and quiet history (`History` class)
- Bench: 899762

#### Test vs 0002

| | |
|---|---|
| Games | 120 |
| Result (W – L – D) | 76 – 20 – 24 |
| Score | 73.3 % |
| Elo | +176 ± 62 |
| Without time forfeits | 63 – 16 – 24, ≈ +171 Elo |
| Time control | 5 s + 0.5 s, Hash 32 MB, Karpov.pgn openings |
| SPRT (0, 10) | stopped early at LLR 1.87 (bounds ±2.94) with a clear lead |

Note: 17 games were lost on time (13 by 0002, 4 by 0003). Most came while other heavy
processes were running on the test machine; without them the result is about the same.

---

### Ynode.Claude 0002

Transposition table and repetition detection.

#### Changes
- Transposition table (`TTable`): native memory aligned to the cache line, 1 MB – 64 GB;
  lock-free 16-byte entries ready to be shared by several threads; cutoffs by bound,
  TT move ordered first, mate scores stored relative to the node
- UCI option `Hash` (default 16 MB), cleared by `ucinewgame`
- Repetition detection: game positions plus the search path; a repeated position scores as a draw
- `PvPath`: every search call fills the best line it is given (replaces the triangular PV table)
- `bench [depth]` command: fixed positions, total node count
- Bench: 1422552

#### Test vs 0001

| | |
|---|---|
| Games | 53 |
| Result (W – L – D) | 28 – 1 – 24 |
| Score | 75.5 % |
| Elo | +195 ± 69 |
| Time control | 5 s + 0.5 s, Hash 32 MB, Karpov.pgn openings |
| SPRT (0, 10) | H1 accepted, LLR 2.96 (bounds ±2.94) |

---

### Ynode.Claude 0001 – Starting point

First version, the base for all later tests.

#### Contents
- Board: bitboard position with make/unmake, incremental Zobrist hash, castling and en passant, FEN in/out
- Attacks: knight / king / pawn tables, magic bitboards for sliders
- Move generation: pseudo-legal, noisy and quiet moves separately; perft verified on the standard positions
- Search: iterative deepening, alpha-beta (negamax, fail-soft), quiescence, check extension,
  fifty-move rule, mate / stalemate detection, PV move first, MVV-LVA for captures
- Time control: movetime, wtime/btime/winc/binc/movestogo, infinite, stop
- Evaluation: material (P 100, N 320, B 330, R 500, Q 900) + rule-based piece-square tables,
  blended by game phase
- UCI: uci, isready, ucinewgame, position, go, stop, quit; debug commands `d`, `perft N`

#### Test

| | |
|---|---|
| Opponent | material-only evaluation (sanity check, not an SPRT) |
| Games | 60 |
| Result (W – L – D) | 22 – 13 – 25 |
| Elo | +52 ± 68 |
| Time control | 5 s + 0.05 s |
