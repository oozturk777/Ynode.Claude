namespace Ynode.Claude;

// The loss gradient of every weight and bias (layout: NnueParameters), summed over a batch:
// NnueMath.Backward adds into it, NnueAdam reads it, Clear() starts the next batch.
public sealed class NnueGradients : NnueParameters
{
}
