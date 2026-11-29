namespace Tracker;

public sealed record SearchProgress(string Stage,int Completed,int Total)
{
    public int Percent=>Total>0?(int)Math.Clamp(100L*Completed/Total,0,100):0;
}
