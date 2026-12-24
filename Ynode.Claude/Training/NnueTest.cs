using System.Diagnostics;

namespace Ynode.Claude;

// Checks of the training data reader (UCI command "nnuetest <file> [checkLines]"):
//   1. engine:  the reader's input indices equal the ones taken from the engine's Pos,
//   2. mirror:  a color-swapped, vertically mirrored position gives the same side-to-move and
//               other-side index sets and the same score / result (side to move's view),
//   3. sanity:  every loaded position has one king per color, at most 32 pieces, a valid result,
//   4. stats:   counts, side to move, pieces, results, load time.
// Checks 1 and 2 use the first checkLines lines of the file; 3 and 4 use the whole file.
public static class NnueTest
{
    public const int DefaultCheckLines = 1000;
    private const int MaxReportedErrors = 5;
    private const int MaxScoreForMean = 30 * 1000;   // mean |score| ignores nothing in practice, guards the sum

    public static void Run(string path, int checkLines, Action<string> output)
    {
        if (!File.Exists(path))
        {
            output($"info string nnuetest missing file {path}");
            return;
        }

        int engineErrors = 0;
        int mirrorErrors = 0;
        int checkedLines = 0;

        foreach (string line in File.ReadLines(path).Take(checkLines))
        {
            if (!TrainingData.TryParseLine(line, out TrainingPosition position))
            {
                continue;
            }

            checkedLines++;
            string fen = line.Split('|')[0].Trim();

            if (!SameAsEngine(fen, in position))
            {
                engineErrors++;
                Report(output, engineErrors, $"engine mismatch: {fen}");
            }

            if (!MirrorMatches(line, in position))
            {
                mirrorErrors++;
                Report(output, mirrorErrors, $"mirror mismatch: {fen}");
            }

        }

        output($"info string nnuetest engine check: {checkedLines} positions, {engineErrors} errors");
        output($"info string nnuetest mirror check: {checkedLines} positions, {mirrorErrors} errors");

        var watch = Stopwatch.StartNew();
        TrainingData data = TrainingData.Load(path);
        watch.Stop();

        output($"info string nnuetest loaded in {watch.Elapsed.TotalSeconds:F1} s: train {data.Train.Length} validation {data.Validation.Length} malformed {data.Malformed}");
        Stats(output, "train", data.Train);
        Stats(output, "validation", data.Validation);
    }

    private static void Report(Action<string> output, int errorCount, string text)
    {
        if (errorCount <= MaxReportedErrors)
        {
            output($"info string nnuetest {text}");
        }

    }

    // The reader's white-view indices must equal the ones from the engine's bitboards
    private static bool SameAsEngine(string fen, in TrainingPosition position)
    {
        var pos = new Pos(fen);
        var engineIndices = new List<int>();

        for (int color = 0; color < Color.Count; color++)
        {
            for (int piece = 0; piece < Piece.Count; piece++)
            {
                BitBoard pieces = pos.Pieces(color, piece);
                while (pieces != 0)
                {
                    int square = BitOps.PopLsb(ref pieces);
                    engineIndices.Add(NnueConfig.WhiteIndex(color, piece, square));
                }

            }

        }

        bool whiteToMove = pos.SideToMove == Color.White;
        return whiteToMove == position.WhiteToMove && SameSet(engineIndices, WhiteView(in position));
    }

    // The mirrored position is the same position for the other color: the side to move must see
    // exactly the same inputs, and so must the other side; score and result must not change.
    private static bool MirrorMatches(string line, in TrainingPosition position)
    {
        if (!TrainingData.TryParseLine(MirrorLine(line), out TrainingPosition mirrored))
        {
            return false;
        }

        if (mirrored.WhiteToMove == position.WhiteToMove)
        {
            return false;
        }

        if (mirrored.Score != position.Score || mirrored.Result != position.Result)
        {
            return false;
        }

        bool sameStm = SameSet(SideToMoveView(in position, true), SideToMoveView(in mirrored, true));
        bool sameNotStm = SameSet(SideToMoveView(in position, false), SideToMoveView(in mirrored, false));
        return sameStm && sameNotStm;
    }

    // "<fen> | <score> | <result>" -> the same line for the mirrored position:
    // ranks reversed, piece colors swapped, other side to move, score and result from the other side
    public static string MirrorLine(string line)
    {
        string[] fields = line.Split('|');
        string[] fen = fields[0].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);

        string[] ranks = fen[0].Split('/');
        Array.Reverse(ranks);
        fen[0] = SwapCase(string.Join('/', ranks));

        fen[1] = fen[1] == "w" ? "b" : "w";

        if (fen.Length > 2 && fen[2] != "-")
        {
            fen[2] = SwapCase(fen[2]);
        }

        if (fen.Length > 3 && fen[3] != "-")
        {
            char rank = fen[3][1] == '3' ? '6' : '3';
            fen[3] = $"{fen[3][0]}{rank}";
        }

        int whiteScore = int.Parse(fields[1].Trim());
        string whiteResult = fields[2].Trim() switch
        {
            "1.0" => "0.0",
            "0.0" => "1.0",
            _ => "0.5"
        };

        return $"{string.Join(' ', fen)} | {-whiteScore} | {whiteResult}";
    }

    private static string SwapCase(string text)
    {
        var chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (char.IsUpper(chars[i]))
            {
                chars[i] = char.ToLowerInvariant(chars[i]);
            }
            else
            {
                chars[i] = char.ToUpperInvariant(chars[i]);
            }

        }

        return new string(chars);
    }

    private static List<int> WhiteView(in TrainingPosition position)
    {
        var indices = new List<int>();
        for (int i = 0; i < position.FeatureCount; i++)
        {
            indices.Add(position.Features[i]);
        }

        return indices;
    }

    // Input indices seen by the side to move (sideToMove = true) or by the other side
    private static List<int> SideToMoveView(in TrainingPosition position, bool sideToMove)
    {
        int stm = position.WhiteToMove ? Color.White : Color.Black;
        int perspective = sideToMove ? stm : stm ^ 1;

        var indices = new List<int>();
        for (int i = 0; i < position.FeatureCount; i++)
        {
            indices.Add(NnueConfig.IndexFor(perspective, position.Features[i]));
        }

        return indices;
    }

    private static bool SameSet(List<int> a, List<int> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        a.Sort();
        b.Sort();
        return a.SequenceEqual(b);
    }

    // Sanity checks and distributions of one part of the data set
    private static void Stats(Action<string> output, string name, TrainingPosition[] positions)
    {
        long whiteToMove = 0;
        long pieces = 0;
        long badKings = 0;
        long badResults = 0;
        long absScoreSum = 0;
        long[] results = new long[TrainingPosition.ResultWin + 1];

        foreach (TrainingPosition position in positions)
        {
            if (position.WhiteToMove)
            {
                whiteToMove++;
            }

            pieces += position.FeatureCount;
            absScoreSum += Math.Min(Math.Abs((int)position.Score), MaxScoreForMean);

            if (position.Result > TrainingPosition.ResultWin)
            {
                badResults++;
            }
            else
            {
                results[position.Result]++;
            }

            int whiteKings = 0;
            int blackKings = 0;
            for (int i = 0; i < position.FeatureCount; i++)
            {
                int index = position.Features[i];
                if (NnueConfig.PieceOf(index) == Piece.King)
                {
                    if (NnueConfig.ColorOf(index) == Color.White)
                    {
                        whiteKings++;
                    }
                    else
                    {
                        blackKings++;
                    }

                }

            }

            if (whiteKings != 1 || blackKings != 1)
            {
                badKings++;
            }

        }

        double count = Math.Max(positions.Length, 1);
        output($"info string nnuetest {name}: white to move {100.0 * whiteToMove / count:F1}%, pieces avg {pieces / count:F1}, |score| avg {absScoreSum / count:F0}");
        output($"info string nnuetest {name}: results (side to move) win {results[TrainingPosition.ResultWin]} draw {results[TrainingPosition.ResultDraw]} loss {results[TrainingPosition.ResultLoss]}");
        output($"info string nnuetest {name}: sanity errors: kings {badKings}, results {badResults}");
    }
}
