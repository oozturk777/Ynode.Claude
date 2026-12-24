using System.Text;

namespace Ynode.Claude;

// UCI protocol: reads commands from stdin, answers on stdout.
// Only parses text; all chess work is done by Engine.
public static class Uci
{
    public const string Name = "Ynode.Claude";
    public const string Version = "0008-dev";   // 0001, 0002, ...: same number as the git tag and the build folder; "-dev" while in progress
    public const string Author = "Orhan Öztürk Supported By Claude";

    public static void Run()
    {
        // UTF-8 without BOM, so "Ö" in the author name reaches the GUI correctly
        Console.OutputEncoding = new UTF8Encoding(false);

        var engine = new Engine(Send);

        string? line;
        while ((line = Console.ReadLine()) != null)
        {
            string[] tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (tokens.Length == 0)
            {
                continue;
            }

            switch (tokens[0])
            {
                case "uci":
                    Send($"id name {Name} {Version}");
                    Send($"id author {Author}");
                    Send($"option name Hash type spin default {TTable.DefaultMB} min {TTable.MinMB} max {TTable.MaxMB}");
                    Send($"option name MoveOverhead type spin default {Searcher.DefaultMoveOverhead} min {Searcher.MinMoveOverhead} max {Searcher.MaxMoveOverhead}");
                    Send("option name EvalFile type string default <empty>");
                    Send("uciok");
                    break;

                case "setoption":
                    HandleSetOption(engine, tokens);
                    break;

                case "isready":
                    Send("readyok");
                    break;

                case "ucinewgame":
                    engine.NewGame();
                    break;

                case "position":
                    HandlePosition(engine, tokens);
                    break;

                case "go":
                    engine.Go(ParseGo(tokens));
                    break;

                case "stop":
                    engine.Stop();
                    break;

                case "quit":
                    engine.Stop();
                    return;

                // --- Debug commands (not part of UCI) ---

                case "d":
                    engine.Print();
                    break;

                case "perft":
                    if (tokens.Length > 1 && int.TryParse(tokens[1], out int depth) && depth > 0)
                    {
                        engine.Perft(depth);
                    }

                    break;

                case "bench":
                    int benchDepth = Bench.DefaultDepth;
                    if (tokens.Length > 1 && int.TryParse(tokens[1], out int value) && value > 0)
                    {
                        benchDepth = value;
                    }

                    engine.Bench(benchDepth);
                    break;

                case "datagen":
                    // datagen <file> <games> <nodes> <seed>
                    if (tokens.Length > 4
                        && int.TryParse(tokens[2], out int games) && games > 0
                        && long.TryParse(tokens[3], out long nodes) && nodes > 0
                        && int.TryParse(tokens[4], out int seed))
                    {
                        engine.Datagen(tokens[1], games, nodes, seed);
                    }

                    break;

                case "datafilter":
                    // datafilter <output | -> <maxScore> <input1> [input2 ...]
                    if (tokens.Length > 3 && int.TryParse(tokens[2], out int maxScore) && maxScore > 0)
                    {
                        engine.DataFilter(tokens[1], maxScore, tokens.Skip(3).ToArray());
                    }

                    break;

                case "nnuetest":
                    // nnuetest <file> [checkLines]
                    if (tokens.Length > 1)
                    {
                        int checkLines = Ynode.Claude.NnueTest.DefaultCheckLines;
                        if (tokens.Length > 2 && int.TryParse(tokens[2], out int lines) && lines > 0)
                        {
                            checkLines = lines;
                        }

                        engine.NnueTest(tokens[1], checkLines);
                    }

                    break;

                case "nnuegradcheck":
                    // nnuegradcheck <file> [positions]
                    if (tokens.Length > 1)
                    {
                        int gradPositions = Ynode.Claude.NnueGradCheck.DefaultPositions;
                        if (tokens.Length > 2 && int.TryParse(tokens[2], out int count) && count > 0)
                        {
                            gradPositions = count;
                        }

                        engine.NnueGradCheck(tokens[1], gradPositions);
                    }

                    break;

                case "nnueevaltest":
                    // nnueevaltest <network> <data> [positions]
                    if (tokens.Length > 2)
                    {
                        int evalPositions = Ynode.Claude.NnueEvalTest.DefaultPositions;
                        if (tokens.Length > 3 && int.TryParse(tokens[3], out int evalCount) && evalCount > 0)
                        {
                            evalPositions = evalCount;
                        }

                        engine.NnueEvalTest(tokens[1], tokens[2], evalPositions);
                    }

                    break;

                case "nnuefitk":
                    // nnuefitk <file>
                    if (tokens.Length > 1)
                    {
                        engine.NnueFitK(tokens[1]);
                    }

                    break;

                case "nnuetrain":
                    // nnuetrain <data> <network> [maxEpochs] [seed]
                    if (tokens.Length > 2)
                    {
                        int maxEpochs = NnueConfig.MaxEpochs;
                        if (tokens.Length > 3 && int.TryParse(tokens[3], out int epochs) && epochs > 0)
                        {
                            maxEpochs = epochs;
                        }

                        int trainSeed = 1;
                        if (tokens.Length > 4 && int.TryParse(tokens[4], out int parsedSeed))
                        {
                            trainSeed = parsedSeed;
                        }

                        engine.NnueTrain(tokens[1], tokens[2], maxEpochs, trainSeed);
                    }

                    break;

                default:
                    // Unknown commands are ignored, as the UCI standard requires
                    break;
            }
        }

        engine.Stop();   // stdin closed
    }

    // position startpos [moves m1 m2 ...]
    // position fen <6 fields> [moves m1 m2 ...]
    private static void HandlePosition(Engine engine, string[] tokens)
    {
        if (tokens.Length < 2)
        {
            return;
        }

        int movesIndex = Array.IndexOf(tokens, "moves");
        int fenEnd = movesIndex >= 0 ? movesIndex : tokens.Length;

        string fen;
        if (tokens[1] == "startpos")
        {
            fen = Pos.StartFen;
        }
        else
        if (tokens[1] == "fen" && fenEnd > 2)
        {
            fen = string.Join(' ', tokens, 2, fenEnd - 2);
        }
        else
        {
            return;
        }

        var moves = new List<string>();
        if (movesIndex >= 0)
        {
            for (int i = movesIndex + 1; i < tokens.Length; i++)
            {
                moves.Add(tokens[i]);
            }
        }

        try
        {
            engine.SetPosition(fen, moves);
        }
        catch (ArgumentException e)
        {
            Send($"info string {e.Message}");
        }
    }

    // setoption name <name> [value <value>]   (the name may contain spaces)
    private static void HandleSetOption(Engine engine, string[] tokens)
    {
        int nameIndex = Array.IndexOf(tokens, "name");
        int valueIndex = Array.IndexOf(tokens, "value");
        if (nameIndex < 0)
        {
            return;
        }

        int nameEnd = valueIndex > nameIndex ? valueIndex : tokens.Length;
        string name = string.Join(' ', tokens, nameIndex + 1, nameEnd - nameIndex - 1);
        string value = valueIndex >= 0 ? string.Join(' ', tokens, valueIndex + 1, tokens.Length - valueIndex - 1) : "";

        if (name.Equals("Hash", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out int megabytes))
        {
            engine.SetHash(megabytes);
        }
        else
        if (name.Equals("MoveOverhead", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out int milliseconds))
        {
            engine.SetMoveOverhead(milliseconds);
        }
        else
        if (name.Equals("EvalFile", StringComparison.OrdinalIgnoreCase))
        {
            engine.SetEvalFile(value);
        }

    }

    // go [depth n] [movetime ms] [wtime ms] [btime ms] [winc ms] [binc ms] [movestogo n] [infinite]
    // A bare "go" (no depth, no time) searches until "stop", like "go infinite".
    private static SearchLimits ParseGo(string[] tokens)
    {
        var limits = new SearchLimits();

        for (int i = 1; i < tokens.Length; i++)
        {
            if (tokens[i] == "infinite")
            {
                limits.Infinite = true;
                continue;
            }

            if (i + 1 >= tokens.Length || !int.TryParse(tokens[i + 1], out int value))
            {
                continue;   // unknown word or missing number (e.g. "ponder"): skip
            }

            switch (tokens[i])
            {
                case "depth":     limits.Depth = value;       i++; break;
                case "movetime":  limits.MoveTime = value;    i++; break;
                case "wtime":     limits.WhiteTime = value;   limits.HasClock = true;   i++; break;
                case "btime":     limits.BlackTime = value;   limits.HasClock = true;   i++; break;
                case "winc":      limits.WhiteInc = value;    i++; break;
                case "binc":      limits.BlackInc = value;    i++; break;
                case "movestogo": limits.MovesToGo = value;   i++; break;
            }
        }

        bool hasLimit = limits.Depth > 0 || limits.MoveTime > 0 || limits.HasClock;
        if (!hasLimit)
        {
            limits.Infinite = true;
        }

        return limits;
    }

    // Console.Out is thread-safe: the search thread also writes through here
    private static void Send(string text)
    {
        Console.WriteLine(text);
    }
}
