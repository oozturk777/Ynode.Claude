namespace Ynode.Claude;

// Sizes and input features of the engine's own network (design: docs/NNUE.md).
//
// Generation 0 uses 768 inputs: color × piece (king included) × square, a1 = 0.
// Every position is seen from two perspectives:
//   white view: the board as it is,
//   black view: colors swapped and the board mirrored vertically (square ^ 56),
// so both sides see "my pieces" first and their own back rank at the bottom.
public static class NnueConfig
{
    public const int Inputs = Color.Count * Piece.Count * Square.Count;   // 768
    // Generation 0: small network. 2.5M positions from 21k games overfit larger networks; best
    // validation loss: 128-32-32 0.0459, 64-16-16 0.0447, 32-16-16 0.0439 (docs/NNUE.md)
    public const int H1 = 32;
    public const int H2 = 16;
    public const int H3 = 16;

    public const int MaxPieces = 32;     // a legal position has at most 32 pieces

    // Training constants (Lambda still to be tuned)
    public const double OutputScale = 400.0;   // network output × OutputScale = evaluation in centipawns
    public const double EvalK = 154.0;         // win probability = sigmoid(centipawns / EvalK); fitted to gen0 with nnuefitk
    public const double Lambda = 0.3;          // target = Lambda × score probability + (1 − Lambda) × game result

    // Training loop
    public const int BatchSize = 4096;
    public const double LearningRate = 1e-3;
    public const double LearningRateDrop = 0.3;   // lr × this when the validation loss did not improve
    public const int Patience = 3;                // stop after this many epochs in a row without improvement
    public const int MaxEpochs = 30;

    // H2, H3 and output weights become int8 × QB in the engine: keep them inside ±127 / 64
    public const int QB = 64;
    public const double HiddenWeightLimit = 127.0 / QB;

    private const int ColorStride = Piece.Count * Square.Count;   // inputs of one color
    private const int PieceStride = Square.Count;                 // inputs of one piece
    private const int MirrorRanks = 56;                           // square ^ 56: a1 <-> a8

    // Input index in the white view
    public static int WhiteIndex(int color, int piece, int square)
    {
        return color * ColorStride + piece * PieceStride + square;
    }

    // Input index of the same piece in the black view
    public static int BlackIndex(int whiteIndex)
    {
        int color = whiteIndex / ColorStride;
        int piece = whiteIndex % ColorStride / PieceStride;
        int square = whiteIndex % PieceStride;
        return (color ^ 1) * ColorStride + piece * PieceStride + (square ^ MirrorRanks);
    }

    // Input index in the view of the given side
    public static int IndexFor(int perspective, int whiteIndex)
    {
        if (perspective == Color.White)
        {
            return whiteIndex;
        }

        return BlackIndex(whiteIndex);
    }

    public static int ColorOf(int whiteIndex)
    {
        return whiteIndex / ColorStride;
    }

    public static int PieceOf(int whiteIndex)
    {
        return whiteIndex % ColorStride / PieceStride;
    }
}
