using System;
namespace Sang
{
    public class GameMain
    {
        public void LoadContent(bool early) { if (early) return; Console.WriteLine("CONTENT"); }
        public void Update() { Console.WriteLine("UPDATE"); }
    }
}
public class Program
{
    public static string Value = "vanilla";
    public static string VersionString { get { return "version"; } }
    public static void Main()
    {
        Console.WriteLine("ENTRY:" + Value);
        var footer = typeof(Program).Assembly.GetType("Sang.Window.Title.WindowTitleFooter");
        if (footer != null) footer.GetMethod("Draw").Invoke(Activator.CreateInstance(footer), null);
        var game = new Sang.GameMain();
        game.LoadContent(true); game.LoadContent(false);
        game.Update(); game.Update();
        Console.WriteLine("DONE:" + Value);
    }
}
