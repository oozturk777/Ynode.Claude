using System.Globalization;

namespace Ynode.Claude;

// Cleans datagen output before training.
// "datafilter <output | -> <maxScore> <input1> [input2 ...]" (UCI command; waits until it is done).
//
// Reads the input files in the given order and keeps a line only if:
//   - it parses as "<fen> | <score> | <result>",
//   - its position was not seen before (key: the first 4 FEN fields, i.e. pieces, side to move,
//     castling and en passant; the move counters are ignored), so repetitions inside a game and
//     the same position in different games are kept once (the first one wins),
//   - |score| <= maxScore.
// Kept lines are written unchanged (white's point of view). With "-" as output nothing is written:
// only the report is printed. The input files are never changed.
public static class DataFilter
{
    private const char FieldSeparator = '|';
    private const int FieldCount = 3;                 // fen | score | result
    private const int KeyFenFields = 4;               // pieces, side to move, castling, en passant
    private const long ProgressLines = 500 * 1000;    // print progress every this many lines read

    // Upper limits of the |score| buckets in the report; the last bucket is "above the last limit"
    private static readonly int[] ScoreBucketLimits = { 100, 300, 600, 1000, 1500, 2000 };

    // FNV-1a, 64 bit: the position key is stored as a hash (about 2.5M keys: a collision is very unlikely)
    private const ulong FnvOffset = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    public static void Run(string outputPath, int maxScore, IReadOnlyList<string> inputPaths, Action<string> output)
    {
        bool writeOutput = outputPath != "-";

        if (writeOutput)
        {
            string fullOutput = Path.GetFullPath(outputPath);
            foreach (string input in inputPaths)
            {
                if (string.Equals(Path.GetFullPath(input), fullOutput, StringComparison.OrdinalIgnoreCase))
                {
                    output("info string datafilter error: the output file is also an input file");
                    return;
                }

            }

        }

        var seen = new HashSet<ulong>();
        long read = 0;
        long malformed = 0;
        long duplicates = 0;
        long scoreDropped = 0;
        long written = 0;
        long whiteWins = 0;
        long draws = 0;
        long blackWins = 0;
        long[] scoreBuckets = new long[ScoreBucketLimits.Length + 1];

        using StreamWriter? writer = writeOutput ? new StreamWriter(outputPath, append: false) : null;

        foreach (string input in inputPaths)
        {
            if (!File.Exists(input))
            {
                output($"info string datafilter missing file {input}");
                continue;
            }

            foreach (string line in File.ReadLines(input))
            {
                read++;

                if (read % ProgressLines == 0)
                {
                    output($"info string datafilter read {read} written {written}");
                }

                if (!TryParse(line, out string key, out int score, out double result))
                {
                    malformed++;
                    continue;
                }

                if (!seen.Add(Hash(key)))
                {
                    duplicates++;
                    continue;
                }

                int absScore = Math.Abs(score);
                scoreBuckets[BucketOf(absScore)]++;

                if (absScore > maxScore)
                {
                    scoreDropped++;
                    continue;
                }

                if (result == 1.0)
                {
                    whiteWins++;
                }
                else
                if (result == 0.0)
                {
                    blackWins++;
                }
                else
                {
                    draws++;
                }

                writer?.WriteLine(line.Trim());
                written++;
            }

        }

        output($"info string datafilter read {read} malformed {malformed} duplicates {duplicates} score>{maxScore} {scoreDropped} written {written}");
        output($"info string datafilter |score| of unique positions: {FormatBuckets(scoreBuckets)}");
        output($"info string datafilter results of written positions (white's view): 1.0 {whiteWins} 0.5 {draws} 0.0 {blackWins}");

        if (!writeOutput)
        {
            output("info string datafilter report only, nothing written");
        }

    }

    // "<fen> | <score> | <result>" -> position key (first 4 FEN fields), score, result (1.0 / 0.5 / 0.0)
    private static bool TryParse(string line, out string key, out int score, out double result)
    {
        key = "";
        score = 0;
        result = 0.0;

        string[] fields = line.Split(FieldSeparator);
        if (fields.Length != FieldCount)
        {
            return false;
        }

        string[] fenFields = fields[0].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fenFields.Length < KeyFenFields)
        {
            return false;
        }

        if (!int.TryParse(fields[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out score))
        {
            return false;
        }

        if (!double.TryParse(fields[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out result))
        {
            return false;
        }

        if (result != 1.0 && result != 0.5 && result != 0.0)
        {
            return false;
        }

        key = string.Join(' ', fenFields, 0, KeyFenFields);
        return true;
    }

    private static ulong Hash(string text)
    {
        ulong hash = FnvOffset;
        foreach (char c in text)
        {
            hash ^= c;
            hash *= FnvPrime;
        }

        return hash;
    }

    private static int BucketOf(int absScore)
    {
        for (int i = 0; i < ScoreBucketLimits.Length; i++)
        {
            if (absScore <= ScoreBucketLimits[i])
            {
                return i;
            }

        }

        return ScoreBucketLimits.Length;
    }

    private static string FormatBuckets(long[] buckets)
    {
        var parts = new List<string>();
        int lower = 0;
        for (int i = 0; i < ScoreBucketLimits.Length; i++)
        {
            parts.Add($"{lower}-{ScoreBucketLimits[i]} {buckets[i]}");
            lower = ScoreBucketLimits[i] + 1;
        }

        parts.Add($">{ScoreBucketLimits[ScoreBucketLimits.Length - 1]} {buckets[ScoreBucketLimits.Length]}");
        return string.Join(", ", parts);
    }
}
