using System.Diagnostics;
using System.Globalization;

namespace Ynode.Claude;

// Training data for the engine's own NNUE: the engine plays itself and writes positions.
// "datagen <file> <games> <nodes> <seed>" (UCI command; runs until the games are done).
// Without a network: generation 0 (material-only evaluation). With a network loaded (EvalFile):
// the next generation, evaluated by that network.
//
// One line per kept position, appended to the file (an interrupted run loses only the game in progress):
//   <fen> | <score> | <result>
// score: the search score in centipawns from white's point of view; result: 1.0 / 0.5 / 0.0 for white.
// The format does not depend on the network design: the trainer reads the FEN.
//
// Kept positions: not in check, the best move is quiet (no capture, no promotion), no mate score:
// the network learns quiet positions, the search handles the tactics.
public static class Datagen
{
    private const int RandomPliesMin = 8;          // random opening moves: every game starts differently
    private const int RandomPliesMax = 12;
    private const int Contempt = 30;               // draws are worth -30 cp for the side that searches
    private const int MaxGamePlies = 400;          // longer games are called a draw
    private const int WinScore = 1500;             // adjudicated as a win after WinPlies plies at or above this
    private const int WinPlies = 6;
    private const int DrawScore = 10;              // adjudicated as a draw after DrawPlies plies within ±this ...
    private const int DrawPlies = 12;
    private const int DrawMinPly = 80;             // ... once the game is this long
    private const int OpeningMaxScore = 600;       // openings that are already decided are thrown away
    private const int ProgressGames = 10;          // print progress every this many games

    // How the games ended (printed with the progress)
    private static readonly Dictionary<string, int> endings = new Dictionary<string, int>();

    private static void CountEnding(string ending)
    {
        endings[ending] = endings.GetValueOrDefault(ending) + 1;
    }

    public static void Run(string path, int games, long nodes, int seed, Action<string> output)
    {
        // Generation 0 (no network loaded): material only, the network learns everything but the piece values.
        // Later generations: the loaded network evaluates (UCI option EvalFile), the search improves on it.
        Eval.MaterialOnly = !NnueEval.IsLoaded;

        var ttable = new TTable(TTable.DefaultMB);
        var searcher = new Searcher(_ => { }, ttable) { Contempt = Contempt };
        var random = new Random(seed);
        var watch = Stopwatch.StartNew();
        long positions = 0;

        using var writer = new StreamWriter(path, append: true);

        for (int game = 1; game <= games; game++)
        {
            ttable.Clear();
            searcher.ClearHistory();
            Eval.NoiseSeed = (ulong)random.NextInt64();
            positions += PlayGame(searcher, random, nodes, writer);
            writer.Flush();

            if (game % ProgressGames == 0 || game == games)
            {
                double seconds = Math.Max(watch.Elapsed.TotalSeconds, 0.001);
                string ended = string.Join(", ", endings.OrderBy(e => e.Key).Select(e => $"{e.Key} {e.Value}"));
                output($"info string datagen games {game} positions {positions} positions/s {positions / seconds:F1} ended: {ended}");
            }
        }
    }

    // Plays one game and writes its positions; returns how many were written
    private static int PlayGame(Searcher searcher, Random random, long nodes, StreamWriter writer)
    {
        var pos = new Pos();
        var keys = new List<ulong> { pos.HashKey };

        if (!PlayRandomOpening(ref pos, random, keys))
        {
            return 0;
        }

        var records = new List<(string Fen, int WhiteScore)>();
        double whiteResult = 0.5;
        int winCount = 0;
        int drawCount = 0;

        for (int ply = 0; ; ply++)
        {
            int us = pos.SideToMove;
            bool inCheck = pos.InCheck(us);

            if (LegalMoveCount(ref pos) == 0)
            {
                // Checkmate: the side to move lost. Stalemate: draw.
                whiteResult = inCheck ? (us == Color.White ? 0.0 : 1.0) : 0.5;
                CountEnding(inCheck ? "mate" : "stalemate");
                break;
            }

            if (pos.FiftyMoveCnt >= 100 || IsThreefold(keys) || ply >= MaxGamePlies)
            {
                whiteResult = 0.5;
                CountEnding(pos.FiftyMoveCnt >= 100 ? "fifty" : ply >= MaxGamePlies ? "maxplies" : "repetition");
                break;
            }

            var limits = new SearchLimits { Nodes = nodes };
            searcher.StopRequested = false;   // the node limit of the previous search set it
            Move best = searcher.Think(ref pos, in limits, keys);
            int score = searcher.LastScore;
            int whiteScore = us == Color.White ? score : -score;

            if (ply == 0 && Math.Abs(score) > OpeningMaxScore)
            {
                CountEnding("opening-discarded");
                return 0;   // the random opening already decided the game
            }

            // A forced mate, or a score far from equal for several plies: the game is decided
            if (Math.Abs(score) >= Searcher.MateBound)
            {
                whiteResult = whiteScore > 0 ? 1.0 : 0.0;
                CountEnding("mate-score");
                break;
            }

            winCount = Math.Abs(score) >= WinScore ? winCount + 1 : 0;
            if (winCount >= WinPlies)
            {
                whiteResult = whiteScore > 0 ? 1.0 : 0.0;
                CountEnding("win-adjudicated");
                break;
            }

            drawCount = ply >= DrawMinPly && Math.Abs(score) <= DrawScore ? drawCount + 1 : 0;
            if (drawCount >= DrawPlies)
            {
                whiteResult = 0.5;
                CountEnding("draw-adjudicated");
                break;
            }

            if (!inCheck && !best.IsCapture && !best.IsPromotion)
            {
                records.Add((pos.ToFen(), whiteScore));
            }

            if (best == Move.None || !pos.MakeMove(best, out _))
            {
                return 0;   // should not happen: the search always gives a legal move here
            }

            keys.Add(pos.HashKey);
        }

        string result = whiteResult.ToString("0.0", CultureInfo.InvariantCulture);
        foreach (var record in records)
        {
            writer.WriteLine($"{record.Fen} | {record.WhiteScore} | {result}");
        }

        return records.Count;
    }

    // RandomPliesMin .. RandomPliesMax random legal moves from the start position; false if the game ended on the way
    private static bool PlayRandomOpening(ref Pos pos, Random random, List<ulong> keys)
    {
        int plies = random.Next(RandomPliesMin, RandomPliesMax + 1);
        for (int i = 0; i < plies; i++)
        {
            var list = new MoveList();
            MoveGen.GenerateAll(in pos, ref list);

            var legal = new List<Move>();
            for (int j = 0; j < list.Count; j++)
            {
                if (pos.IsLegal(list[j]))
                {
                    legal.Add(list[j]);
                }
            }

            if (legal.Count == 0)
            {
                return false;
            }

            pos.MakeMove(legal[random.Next(legal.Count)], out _);
            keys.Add(pos.HashKey);
        }

        return true;
    }

    private static int LegalMoveCount(ref Pos pos)
    {
        var list = new MoveList();
        MoveGen.GenerateAll(in pos, ref list);

        int count = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (pos.IsLegal(list[i]))
            {
                count++;
            }
        }

        return count;
    }

    // The current position (last key) occurred at least three times
    private static bool IsThreefold(List<ulong> keys)
    {
        ulong current = keys[keys.Count - 1];
        int count = 0;
        foreach (ulong key in keys)
        {
            if (key == current)
            {
                count++;
            }
        }

        return count >= 3;
    }
}
