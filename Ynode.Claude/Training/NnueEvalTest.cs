using System.Diagnostics;

namespace Ynode.Claude;

// Checks the engine's float network against the trainer (UCI command "nnueevaltest <network> <data> [positions]"):
//   1. trainer: the engine's output (float, from Pos bitboards) against the trainer's Forward
//               (double, from the data line), in centipawns: largest difference, and how many
//               rounded scores differ,
//   2. mirror:  the color-swapped, mirrored position must get the same evaluation,
//   3. incremental: after every legal move (and every reply, for the first positions) the
//               accumulators updated move by move (NnueEval.Update, as in the search) must give
//               the same evaluation as accumulators computed from scratch,
//   4. speed:   evaluations per second.
// The command loads the network for the test and unloads it at the end.
public static class NnueEvalTest
{
    public const int DefaultPositions = 10 * 1000;
    private const int MaxReportedErrors = 5;
    private const double SpeedSeconds = 2.0;
    private const int TwoPlyPositions = 1000;   // replies too: two updates in a row

    public static void Run(string networkPath, string dataPath, int positionCount, Action<string> output)
    {
        if (!File.Exists(networkPath) || !File.Exists(dataPath))
        {
            output("info string nnueevaltest missing file");
            return;
        }

        NnueNetwork trainerNet = NnueFile.Load(networkPath);
        NnueEval.Load(networkPath);

        var positions = new List<Pos>();
        double maxDifference = 0.0;
        int roundedDifferent = 0;
        int mirrorErrors = 0;
        long absScoreSum = 0;

        foreach (string line in File.ReadLines(dataPath).Take(positionCount))
        {
            if (!TrainingData.TryParseLine(line, out TrainingPosition position))
            {
                continue;
            }

            var pos = new Pos(line.Split('|')[0].Trim());
            positions.Add(pos);

            NnueMath.Forward(trainerNet, in position, out NnueForward forward);
            double trainerCp = forward.Output * NnueConfig.OutputScale;
            double engineCp = NnueEval.Output(in pos) * NnueConfig.OutputScale;
            maxDifference = Math.Max(maxDifference, Math.Abs(trainerCp - engineCp));

            int engineScore = NnueEval.Evaluate(in pos);
            absScoreSum += Math.Abs(engineScore);
            if ((int)Math.Round(trainerCp) != engineScore)
            {
                roundedDifferent++;
            }

            var mirrored = new Pos(NnueTest.MirrorLine(line).Split('|')[0].Trim());
            if (NnueEval.Evaluate(in mirrored) != engineScore)
            {
                mirrorErrors++;
                if (mirrorErrors <= MaxReportedErrors)
                {
                    output($"info string nnueevaltest mirror mismatch: {line.Split('|')[0].Trim()}");
                }

            }

        }

        int count = Math.Max(positions.Count, 1);
        output($"info string nnueevaltest positions {positions.Count} max difference to trainer {maxDifference:F4} cp, rounded scores different {roundedDifferent}");
        output($"info string nnueevaltest mirror errors {mirrorErrors}, |eval| avg {absScoreSum / count} cp");

        IncrementalCheck(positions, output);

        // Speed: evaluate the positions again and again for a while
        long evaluations = 0;
        long checksum = 0;
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < SpeedSeconds)
        {
            foreach (Pos pos in positions)
            {
                checksum += NnueEval.Evaluate(in pos);
                evaluations++;
            }

        }

        watch.Stop();
        output($"info string nnueevaltest speed {evaluations / watch.Elapsed.TotalSeconds:F0} evaluations/s (checksum {checksum})");

        NnueEval.Unload();
    }

    // Updated accumulators against accumulators from scratch, after one move and after a reply
    private static void IncrementalCheck(List<Pos> positions, Action<string> output)
    {
        var root = new NnueAccumulator();
        var child = new NnueAccumulator();
        var grandchild = new NnueAccumulator();
        long checkedPositions = 0;
        double maxDifference = 0.0;
        int roundedDifferent = 0;

        void Compare(ref NnueAccumulator updated, in Pos position)
        {
            checkedPositions++;
            double updatedCp = NnueEval.Output(ref updated, position.SideToMove) * NnueConfig.OutputScale;
            double scratchCp = NnueEval.Output(in position) * NnueConfig.OutputScale;
            maxDifference = Math.Max(maxDifference, Math.Abs(updatedCp - scratchCp));

            if (NnueEval.Evaluate(ref updated, position.SideToMove) != NnueEval.Evaluate(in position))
            {
                roundedDifferent++;
                if (roundedDifferent <= MaxReportedErrors)
                {
                    output($"info string nnueevaltest incremental mismatch: hash {position.HashKey:X16}");
                }

            }

        }

        for (int k = 0; k < positions.Count; k++)
        {
            Pos pos = positions[k];
            NnueEval.Refresh(in pos, ref root);

            var moves = new MoveList();
            MoveGen.GenerateAll(in pos, ref moves);
            for (int m = 0; m < moves.Count; m++)
            {
                int us = pos.SideToMove;
                if (!pos.MakeMove(moves[m], out UnmakeInfo undo))
                {
                    continue;
                }

                NnueEval.Update(in root, ref child, moves[m], us);
                Compare(ref child, in pos);

                if (k < TwoPlyPositions)
                {
                    var replies = new MoveList();
                    MoveGen.GenerateAll(in pos, ref replies);
                    for (int r = 0; r < replies.Count; r++)
                    {
                        int them = pos.SideToMove;
                        if (!pos.MakeMove(replies[r], out UnmakeInfo replyUndo))
                        {
                            continue;
                        }

                        NnueEval.Update(in child, ref grandchild, replies[r], them);
                        Compare(ref grandchild, in pos);
                        pos.UnmakeMove(replies[r], in replyUndo);
                    }

                }

                pos.UnmakeMove(moves[m], in undo);
            }

        }

        output($"info string nnueevaltest incremental positions {checkedPositions} max difference {maxDifference:F4} cp, rounded scores different {roundedDifferent}");
    }
}
