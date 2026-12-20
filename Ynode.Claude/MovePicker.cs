using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Staged move generation: moves are produced one at a time, best first, and generated only when needed.
// Most nodes cut off after the first move or two, so the quiet moves are often never generated.
//
//   1. TT move        no generation, only a pseudo-legality check
//   2. PV move        move of the previous iteration's PV at this ply, checked the same way
//   3. noisy moves    captures and promotions, by MVV-LVA
//   4. quiet moves    (not in quiescence, unless in check)
//
// A move given by stage 1 or 2 is skipped when it comes again in stage 3 or 4.
// Like the generator, the picker gives pseudo-legal moves: the caller still checks legality after MakeMove.
// A stack-only struct: create it as a local in the search, like MoveList.
public ref struct MovePicker
{
    private const int StageTTMove = 0;
    private const int StagePvMove = 1;
    private const int StageGenerateNoisy = 2;
    private const int StageNoisy = 3;
    private const int StageGenerateQuiet = 4;
    private const int StageQuiet = 5;
    private const int StageDone = 6;

    private MoveList moves;
    private InlineArray256<int> scores;
    private int index;
    private int stage;

    private readonly Move ttMove;
    private readonly Move pvMove;
    private readonly bool noisyOnly;   // quiescence when not in check

    // 'ttMove' must already be checked (MoveGen.MoveFromKey does that); 'pvMove' is checked here.
    public MovePicker(Move ttMove, Move pvMove, bool noisyOnly)
    {
        this.ttMove = ttMove;
        this.pvMove = pvMove;
        this.noisyOnly = noisyOnly;
        stage = StageTTMove;
    }

    // The next move, or Move.None when there are no more.
    // 'pos' must be the same position on every call (moves made in between are taken back).
    public Move Next(in Pos pos)
    {
        while (true)
        {
            switch (stage)
            {
                case StageTTMove:
                    stage = StagePvMove;
                    if (ttMove != Move.None && Allowed(ttMove))
                    {
                        return ttMove;
                    }
                    break;

                case StagePvMove:
                    stage = StageGenerateNoisy;
                    if (pvMove != Move.None && pvMove != ttMove && Allowed(pvMove) && MoveGen.IsPseudoLegal(in pos, pvMove))
                    {
                        return pvMove;
                    }
                    break;

                case StageGenerateNoisy:
                    moves.Clear();
                    MoveGen.GenerateNoisy(in pos, ref moves);
                    ScoreNoisy();
                    index = 0;
                    stage = StageNoisy;
                    break;

                case StageNoisy:
                {
                    Move move = PickBest();
                    if (move != Move.None)
                    {
                        return move;
                    }
                    stage = noisyOnly ? StageDone : StageGenerateQuiet;
                    break;
                }

                case StageGenerateQuiet:
                    moves.Clear();
                    MoveGen.GenerateQuiet(in pos, ref moves);
                    for (int i = 0; i < moves.Count; i++)
                    {
                        scores[i] = 0;
                    }
                    index = 0;
                    stage = StageQuiet;
                    break;

                case StageQuiet:
                {
                    Move move = PickBest();
                    if (move != Move.None)
                    {
                        return move;
                    }
                    stage = StageDone;
                    break;
                }

                default:
                    return Move.None;
            }
        }
    }

    // In quiescence (not in check) only noisy moves may be given
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly bool Allowed(Move move)
    {
        return !noisyOnly || move.IsCapture || move.IsPromotion;
    }

    // Captures: most valuable victim, least valuable attacker (victim * 8 - attacker: QxP < PxQ).
    // Queen promotions on top; under-promotions last.
    private void ScoreNoisy()
    {
        for (int i = 0; i < moves.Count; i++)
        {
            Move move = moves[i];
            int score = 0;
            if (move.IsCapture)
            {
                score += (move.CapturedPiece + 1) * 8 - move.MovingPiece;
            }
            if (move.PromotionPiece == Piece.Queen)
            {
                score += 64;
            }
            scores[i] = score;
        }
    }

    // Selection sort, one step: the best remaining move, skipping the TT and PV moves already given.
    private Move PickBest()
    {
        while (index < moves.Count)
        {
            int best = index;
            for (int i = index + 1; i < moves.Count; i++)
            {
                if (scores[i] > scores[best])
                {
                    best = i;
                }
            }

            if (best != index)
            {
                moves.Swap(index, best);
                (scores[index], scores[best]) = (scores[best], scores[index]);
            }

            Move move = moves[index++];
            if (move != ttMove && move != pvMove)
            {
                return move;
            }
        }
        return Move.None;
    }
}
