# Ynode.Claude – Changelog

Versions are numbered 0001, 0002, ... The same number is used for the git tag and release
(`Ynode.Claude_0001`), the UCI name (`id name Ynode.Claude 0001`) and the build folder (`Ynode.Claude_0001\`).
Every version after 0001 is accepted only after an Elo test against the previous one.

## 0004 – Aspiration windows, late move reductions (2026-12-20)

Test vs 0003: +134 ± 43 Elo, SPRT (0, 10) passed after 210 games (details in the release notes).

- Aspiration windows: from depth 4, ±25 around the last score, doubled on a fail low / high,
  full window past 1000; not around mate scores
- Late move reductions (`LMR` class): table 0.75 + ln(depth) · ln(move number) / 2.25,
  one less in PV nodes; from depth 3, after 3 legal moves (4 in PV nodes), for quiet moves
  that are not killers, not in check and not giving check; reduced zero-window search,
  full re-search if it beats alpha
- `Pos.MakeMove` returns false and takes the move back itself when it leaves the own king
  in check; new `Pos.IsLegal`
- Known weakness: null move in zugzwang (e.g. Morphy's mate in 2 with 1.Ra6!) is now missed
- Bench: 304566

## 0003 – Null move, staged move generation, killers and history (2026-12-20)

Test vs 0002: +176 ± 62 Elo after 120 games; SPRT (0, 10) stopped early at LLR 1.87 with a clear lead (details in the release notes).

- Null move pruning: R = 3, from depth 3, not in check or without pieces,
  not twice in a row; a mate found after the pass is not trusted
- Staged move generation (`MovePicker`): TT move, PV move, captures by MVV-LVA,
  killers, quiet moves by history; quiet moves are generated only when needed
- `MoveGen.MoveFromKey` / `IsPseudoLegal`: TT moves and killers are checked
  before they are played (cross-checked against the generator on 82,339 positions)
- Killer moves (two per ply) and quiet history (`History` class): history grows by
  depth² on a quiet beta cutoff, halved at each `go`, cleared by `ucinewgame`
- Renames: `BitOps.GetBit` → `IsSet`, `EnPassantSquare` → `EPSquare`
- Bench: 899762

## 0002 – Transposition table, repetition detection (2026-12-20)

Test vs 0001: +195 ± 69 Elo, SPRT (0, 10) passed after 53 games (details in the release notes).

- Transposition table (`TTable`): native memory aligned to the cache line, 1 MB – 64 GB,
  any size; lock-free 16-byte entries (key ^ data check) ready to be shared by several threads;
  cutoffs by bound, TT move ordered first, mate scores stored relative to the node;
  UCI option `Hash` (default 16 MB), cleared by `ucinewgame`
- Repetition detection (`RepetitionHistory`): game positions from the `position` command
  plus the search path; a repeated position scores as a draw (not at the root)
- `PvPath`: every search call fills the best line it is given (replaces the triangular PV table)
- Generic `InlineArray128` / `InlineArray256`, size checked at compile time
- `bench [depth]` command: fixed positions, total node count
- Bench: 1422552

## 0001 – Starting point (2026-12-17)

No Elo test: first version, the base for all later tests.

- Board: bitboard `Pos` struct with make/unmake, incremental Zobrist hash
  (fixed SplitMix64 keys with checksum), castling and en passant, FEN in/out
- Attacks: knight / king / pawn tables, magic bitboards for sliders
- Move generation (`MoveGen`): pseudo-legal; noisy (captures + all promotions) and quiet
  moves separately; legality by checking the own king after the move
- Perft verified on the standard positions (start, Kiwipete, positions 3–6)
- Search: iterative deepening, alpha-beta (negamax, fail-soft), quiescence
  (stand pat; all moves when in check), check extension, fifty-move rule,
  mate / stalemate detection, PV move first, MVV-LVA for captures
- Time control: movetime, wtime/btime/winc/binc/movestogo, infinite, stop
- Evaluation: material (P 100, N 320, B 330, R 500, Q 900) + piece-square tables
  built from simple rules (pawn advance, center for minor pieces / queen,
  rook on 7th, king safety in the middlegame / king to the center in the endgame,
  blended by game phase)
  - Check match vs material only: 60 games, 5+0.05, +22 −13 =25, Elo +52 ± 68
    (sanity check, not an SPRT)
- UCI: uci, isready, ucinewgame, position, go, stop, quit; debug commands `d`, `perft N`
