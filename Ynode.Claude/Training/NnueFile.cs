namespace Ynode.Claude;

// The floating point network on disk (the trainer's own format; the engine will get a quantized file):
//   magic "YNN0", inputs, H1, H2, H3 (int32 each), then every parameter as a double,
//   group after group in NnueNetwork.Groups() order, row after row.
public static class NnueFile
{
    private const uint Magic = 0x304E4E59;   // "YNN0" in little-endian byte order

    public static void Save(NnueNetwork net, string path)
    {
        // Write to a temporary file first: an interrupted save never leaves a broken network
        string temporary = path + ".tmp";
        using (var writer = new BinaryWriter(File.Create(temporary)))
        {
            writer.Write(Magic);
            writer.Write(NnueConfig.Inputs);
            writer.Write(NnueConfig.H1);
            writer.Write(NnueConfig.H2);
            writer.Write(NnueConfig.H3);

            foreach ((string _, double[][] rows) in net.Groups())
            {
                foreach (double[] row in rows)
                {
                    foreach (double value in row)
                    {
                        writer.Write(value);
                    }

                }

            }

        }

        File.Move(temporary, path, overwrite: true);
    }

    public static NnueNetwork Load(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));

        if (reader.ReadUInt32() != Magic)
        {
            throw new InvalidDataException($"{path} is not a YNN0 network");
        }

        int inputs = reader.ReadInt32();
        int h1 = reader.ReadInt32();
        int h2 = reader.ReadInt32();
        int h3 = reader.ReadInt32();
        if (inputs != NnueConfig.Inputs || h1 != NnueConfig.H1 || h2 != NnueConfig.H2 || h3 != NnueConfig.H3)
        {
            throw new InvalidDataException($"{path}: sizes {inputs}-{h1}-{h2}-{h3} do not match this build");
        }

        var net = new NnueNetwork();
        foreach ((string _, double[][] rows) in net.Groups())
        {
            foreach (double[] row in rows)
            {
                for (int i = 0; i < row.Length; i++)
                {
                    row[i] = reader.ReadDouble();
                }

            }

        }

        return net;
    }
}
