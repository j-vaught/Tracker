namespace Tracker;
internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
        if(args.Contains("--self-test")) return SelfTests.Run(args);
        ApplicationConfiguration.Initialize();
        Application.ThreadException+=(_,e)=>MessageBox.Show(e.Exception.Message,"Tracker error",MessageBoxButtons.OK,MessageBoxIcon.Error);
        try { Application.Run(new MainForm(args.FirstOrDefault(x=>!x.StartsWith("--")))); return 0; }
        catch(Exception ex) { MessageBox.Show(ex.ToString(),"Tracker startup error"); return 1; }
        }
        finally{TrackerTemp.Cleanup(includeCommitted:!args.Contains("--self-test"));}
    }
}
