namespace Tracker;

internal sealed class IndexProgressReporter(Action<string>? report,Func<long>? clock=null)
{
    long last=long.MinValue;string previousStage="";
    public void Report(string stage,int completed=0,int total=-1,string detail="",bool force=false)
    {
        if(report==null)return;
        long now=clock?.Invoke()??Environment.TickCount64;
        if(!force&&stage==previousStage&&now-last<100)return;
        previousStage=stage;last=now;
        string count=total>=0?$" {completed:N0}/{total:N0}"+(total>0?$" ({Math.Clamp((long)completed*100/total,0,100)}%)":""):
            completed>0?$" {completed:N0} files found":"";
        report(stage+count+(detail.Length>0?" — "+detail:""));
    }
}
