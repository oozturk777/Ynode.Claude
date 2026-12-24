namespace Ynode.Claude;

// The loss gradient with respect to every layer's Sum (before CReLU) for one position.
// Only NnueMath.Backward uses it: a local struct there, on its way from the output back to the
// inputs. Names follow NnueForward.
public struct NnueBackward
{
    public NnueH1Values H1WhiteSumGradient;
    public NnueH1Values H1BlackSumGradient;
    public NnueH2Values H2SumGradient;
    public NnueH3Values H3SumGradient;
}
