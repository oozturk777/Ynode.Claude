namespace Ynode.Claude;

// The layer values of one position: NnueMath.Forward writes them (out), NnueMath.Backward reads
// them (in). A struct with inline arrays: no heap objects, passed by reference, never copied.
//
// Every layer has a Sum (weighted sum + bias, before CReLU) and an Activated value
// (Activated = CReLU(Sum), what the next layer gets). H1 has two accumulators, one per point of view:
//   White: the pieces as white sees them,
//   Black: the pieces as black sees them (colors swapped, squares mirrored).
// They do not depend on the side to move; only H2 picks which one meets H2WeightsStm.
public struct NnueForward
{
    public NnueH1Values H1WhiteSum;
    public NnueH1Values H1BlackSum;
    public NnueH1Values H1WhiteActivated;
    public NnueH1Values H1BlackActivated;

    public NnueH2Values H2Sum;
    public NnueH2Values H2Activated;

    public NnueH3Values H3Sum;
    public NnueH3Values H3Activated;

    public double Output;
}
