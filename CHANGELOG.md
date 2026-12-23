# Ynode.Claude – Changelog

Versions are numbered 0001, 0002, ... The same number is used for the git tag and release
(`Ynode.Claude_0001`), the UCI name (`id name Ynode.Claude 0001`) and the build folder (`Ynode.Claude_0001\`).
Every version after 0001 is accepted only after an Elo test against the previous one.

## 0007 – History package, principal variation search, TT in quiescence (2026-12-23)

Test vs 0006: +173 ± 91 Elo, SPRT (0, 30) passed after 39 games (21 – 3 – 15; details in the release notes).

- `History` holds separate classes: `Killers`, `QuietHistory`, `CounterMoves`, `ContinuationHistory`
- Quiet history: bonus for the cutoff move, penalty for the quiet moves searched before it;
  gravity update (score += change − score · |change| / 16384); amount min(16·d² + 32·d + 16, 1200)
- Search stack (`SearchStackItem[]` in `Searcher`): the move of every ply, two entries before the root
- Counter moves [previous piece][previous to]: picker stage after the killers, not reduced by LMR
- Continuation history [previous piece][previous to][piece][to] for one and two plies back;
  quiet move score = from-to history + both
- Killers of ply + 1 cleared on entering a node
- MovePicker takes the `History` container (also in quiescence: check evasions ordered by history);
  killers and the counter move are skipped later only as quiet moves
- Full principal variation search: zero window for every move after the first, re-searched
  at full depth / with the full window only when needed
- Quiescence: TT cutoffs, TT move first, results stored with depth 0; a depth-0 result never
  replaces a main search result
- Named sizes (`Color.Count`, `Piece.Count`, `Piece.ColoredCount`, `Castling.Count`,
  `Square.FileCount` …), `UndoInfo` → `UnmakeInfo`, `TTable.Probe` → `LookUp`
- Bench: 29328

## 0006 – Static exchange evaluation (2026-12-23)

Test vs 0005: +35 ± 45 Elo after 149 games, SPRT (0, 15) not decided (LLR 0.79); accepted at
the cut-off agreed in advance (Elo > 0). All four runs together (290 games): about +28 Elo.

- `SEE` class: swap-list exchange on the target square, least valuable attacker first, x-rays
  re-scanned after each capture; promotions and en passant of the move; the king only captures
  when it cannot be taken back; pins, checks and recapture promotions ignored. Piece values from
  `Eval.PieceValue`, king 20000. Cross-checked against a brute-force exchange search
  (375,440 positions, 10,025,750 moves, 0 differences)
- `SEE.TakesEqualOrMore`: a capture of a piece worth at least the capturer, SEE known >= 0
- `Pos.AttackersTo(square, occupied)`: attackers of both colors
- MovePicker: noisy moves with SEE < 0 are kept back (moved to the front of the move list) and given
  after the quiet moves; `IsBadNoisy`, `SeeKnown`, `LastSee` for the search
- Quiescence: not in check, the loop stops at the first losing capture
- SEE pruning: depth <= 8, not the root, not in check, never the first move, not near a forced loss,
  not for checking moves: skipped if SEE < −100 · depth (quiet) or −20 · depth² (noisy)
- Bench: 89534

## 0005 – Reverse futility, futility and late move pruning (2026-12-23)

Test vs 0004: +147 ± 79 Elo, SPRT (0, 30) passed after 55 games (details in the release notes).

- Static evaluation computed once per node (not in check), shared by the pruning decisions
- Reverse futility pruning: not on the PV, not in check, depth <= 6:
  if staticEval - 80 · depth >= beta, return without searching
- Futility pruning: not on the PV, not in check, depth <= 3:
  if staticEval + 100 + 100 · depth <= alpha, quiet moves that do not give check are skipped
- Late move pruning: not on the PV, not in check, depth <= 3:
  only the first 3 + depth² quiet moves are searched (checks excepted)
- A stopped iteration is not thrown away: a root move searched to the end that beat
  the previous best (or failed high) is played
- Style: an empty line after every if / else block
- Bench: 254051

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
