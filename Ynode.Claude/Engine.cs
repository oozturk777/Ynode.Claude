namespace Ynode.Claude;

// Holds the root position (set by "position ...") and runs the search on its own thread.
// Knows nothing about UCI text: Uci parses commands and calls these methods.
public sealed class Engine
{
    // Search thread stack: room for deep recursion (and copy-make later)
    private const int SearchStackSize = 16 * 1024 * 1024;   // 16 MB

    private readonly Action<string> output;   // where "bestmove ..." and "info ..." lines go
    private readonly TTable ttable = new TTable(TTable.DefaultMB);   // one table, shared by all searchers
    private readonly Searcher searcher;

    private Pos rootPosition = new Pos();     // set by "position ...": the next search starts from here
    private readonly List<ulong> gameKeys = new List<ulong>();   // hash keys of the game so far, rootPosition last
    private Thread? searchThread;

    public Engine(Action<string> output)
    {
        this.output = output;
        searcher = new Searcher(output, ttable);
        gameKeys.Add(rootPosition.HashKey);
    }

    public void NewGame()
    {
        Stop();
        rootPosition = new Pos();
        gameKeys.Clear();
        gameKeys.Add(rootPosition.HashKey);
        ttable.Clear();
        searcher.ClearHistory();
    }

    // "setoption name Hash value <MB>"
    public void SetHash(int megabytes)
    {
        Stop();
        megabytes = Math.Clamp(megabytes, TTable.MinMB, TTable.MaxMB);
        try
        {
            ttable.Resize(megabytes);
        }
        catch (OutOfMemoryException)
        {
            ttable.Resize(TTable.DefaultMB);
            output($"info string not enough memory for Hash {megabytes} MB, using {TTable.DefaultMB} MB");
        }
    }

    // "setoption name MoveOverhead value <ms>"
    public void SetMoveOverhead(int milliseconds)
    {
        Stop();
        searcher.MoveOverhead = Math.Clamp(milliseconds, Searcher.MinMoveOverhead, Searcher.MaxMoveOverhead);
    }

    // "setoption name EvalFile value <file>": loads the network; an empty value or "<empty>"
    // goes back to the hand-made evaluation. The table is cleared: its scores came from the other evaluation.
    public void SetEvalFile(string path)
    {
        Stop();
        ttable.Clear();

        if (path.Length == 0 || path == "<empty>")
        {
            NnueEval.Unload();
            output("info string EvalFile none: hand-made evaluation");
            return;
        }

        try
        {
            NnueEval.Load(path);
            output($"info string EvalFile {path} loaded: {NnueConfig.Inputs}-{NnueConfig.H1}-{NnueConfig.H2}-{NnueConfig.H3} float");
        }
        catch (Exception e)
        {
            NnueEval.Unload();
            output($"info string EvalFile {path} not loaded ({e.Message}): hand-made evaluation");
        }

    }

    // "position startpos|fen ... moves m1 m2 ..."
    public void SetPosition(string fen, IReadOnlyList<string> moves)
    {
        Stop();
        var pos = new Pos(fen);
        gameKeys.Clear();
        gameKeys.Add(pos.HashKey);

        foreach (string uci in moves)
        {
            if (!TryFindLegalMove(ref pos, uci, out Move move))
            {
                output($"info string illegal or unknown move {uci}, ignoring the rest");
                break;
            }

            pos.MakeMove(move, out _);   // legal: TryFindLegalMove checked it
            gameKeys.Add(pos.HashKey);
        }
        rootPosition = pos;
    }

    // Starts the search on its own thread; it prints "bestmove" when it ends.
    public void Go(SearchLimits limits)
    {
        Stop();
        searcher.StopRequested = false;
        Pos searchRoot = rootPosition;          // the search thread's own copy; rootPosition stays untouched
        ulong[] searchKeys = gameKeys.ToArray();   // same for the game keys
        searchThread = new Thread(() => Search(searchRoot, limits, searchKeys), SearchStackSize)
        {
            IsBackground = true,
            Name = "Search"
        };
        searchThread.Start();
    }

    // Asks a running search to stop and waits until it has printed "bestmove".
    public void Stop()
    {
        searcher.StopRequested = true;
        searchThread?.Join();
        searchThread = null;
    }

    public void Print()
    {
        rootPosition.Print();
    }

    public void Perft(int depth)
    {
        Pos pos = rootPosition;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        long nodes = Ynode.Claude.Perft.Divide(ref pos, depth);
        watch.Stop();
        output($"Time: {watch.ElapsedMilliseconds} ms, {nodes / Math.Max(watch.Elapsed.TotalSeconds, 0.001) / 1e6:F2} Mnps");
    }

    // "bench [depth]": fixed positions, fixed depth, total node count. Waits until it is done.
    public void Bench(int depth)
    {
        Stop();
        var silent = new Searcher(_ => { }, ttable);
        var thread = new Thread(() => Ynode.Claude.Bench.Run(silent, ttable, depth, output), SearchStackSize)
        {
            IsBackground = true,
            Name = "Bench"
        };
        thread.Start();
        thread.Join();
    }

    // "datagen <file> <games> <nodes> <seed>": self-play training data. Waits until it is done.
    // Uses its own table and searcher, and switches this process to the material-only evaluation.
    public void Datagen(string path, int games, long nodes, int seed)
    {
        Stop();
        var thread = new Thread(() => Ynode.Claude.Datagen.Run(path, games, nodes, seed, output), SearchStackSize)
        {
            IsBackground = true,
            Name = "Datagen"
        };
        thread.Start();
        thread.Join();
    }

    // "datafilter <output | -> <maxScore> <input1> [input2 ...]": cleans datagen output. Waits until it is done.
    public void DataFilter(string outputPath, int maxScore, IReadOnlyList<string> inputPaths)
    {
        Stop();
        Ynode.Claude.DataFilter.Run(outputPath, maxScore, inputPaths, output);
    }

    // "nnuetest <file> [checkLines]": checks the training data reader. Waits until it is done.
    public void NnueTest(string path, int checkLines)
    {
        Stop();
        Ynode.Claude.NnueTest.Run(path, checkLines, output);
    }

    // "nnuegradcheck <file> [positions]": checks the network's backward pass. Waits until it is done.
    public void NnueGradCheck(string path, int positions)
    {
        Stop();
        Ynode.Claude.NnueGradCheck.Run(path, positions, output);
    }

    // "nnuefitk <file>": the K that fits the data's scores to its results. Waits until it is done.
    public void NnueFitK(string path)
    {
        Stop();
        Ynode.Claude.NnueFitK.Run(path, output);
    }

    // "nnuetrain <data> <network> [maxEpochs] [seed]": trains the network. Waits until it is done.
    public void NnueTrain(string dataPath, string networkPath, int maxEpochs, int seed)
    {
        Stop();
        Ynode.Claude.NnueTrainer.Run(dataPath, networkPath, maxEpochs, seed, output);
    }

    // "nnueevaltest <network> <data> [positions]": the engine's network against the trainer. Waits until it is done.
    // Leaves the hand-made evaluation active afterwards (EvalFile has to be set again).
    public void NnueEvalTest(string networkPath, string dataPath, int positions)
    {
        Stop();
        ttable.Clear();
        Ynode.Claude.NnueEvalTest.Run(networkPath, dataPath, positions, output);
    }

    // Runs on the search thread
    private void Search(Pos pos, SearchLimits limits, ulong[] keys)
    {
        Move best = searcher.Think(ref pos, in limits, keys);
        output($"bestmove {best.ToUci()}");
    }

    // Finds the legal move whose UCI text is 'uci' ("e2e4", "e7e8q").
    // The generated move carries the moving / captured piece and the flag.
    private static bool TryFindLegalMove(ref Pos pos, string uci, out Move found)
    {
        var moves = new MoveList();
        MoveGen.GenerateAll(in pos, ref moves);

        for (int i = 0; i < moves.Count; i++)
        {
            Move move = moves[i];
            if (move.ToUci() != uci)
            {
                continue;
            }

            if (pos.IsLegal(move))
            {
                found = move;
                return true;
            }
        }

        found = Move.None;
        return false;
    }
}
