namespace Tracker;

// A timer tick only reads these counters. Directory scans require a change notification
// (debounced during file copies), or a five-minute recovery check for missed events.
internal sealed class RefreshSchedule(long now)
{
    internal const long ReconcileMilliseconds=5*60*1000;
    internal const long DebounceMilliseconds=1500;
    long lastScan=now,lastChange=now;
    int revision,serviced;
    public void Notify(long when){Interlocked.Exchange(ref lastChange,when);Interlocked.Increment(ref revision);}
    public bool Due(long when)=>when-Interlocked.Read(ref lastScan)>=ReconcileMilliseconds ||
        (Volatile.Read(ref revision)!=Volatile.Read(ref serviced)&&when-Interlocked.Read(ref lastChange)>=DebounceMilliseconds);
    public int Begin()=>Volatile.Read(ref revision);
    public void Complete(int captured,long when){Volatile.Write(ref serviced,captured);Interlocked.Exchange(ref lastScan,when);}
}
