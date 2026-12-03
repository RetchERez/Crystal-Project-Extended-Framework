using System;
namespace Sang.Gfx
{
    public static class Fonts
    {
        public static void Draw(int font, string text, string position, string color, float scale, int justify)
        {
            Console.WriteLine("DRAW:" + text + ":" + position + ":" + color + ":" +
                              scale.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + justify);
        }
    }
}
namespace Sang.Window
{
    public sealed class Anchor
    {
        private readonly string name;
        public Anchor(string value) { name = value; }
        public string Offset(int x, int y) { return name + ":" + y; }
    }
    public static class CAnchor
    {
        public static readonly Anchor BotLeft = new Anchor("BotLeft");
        public static readonly Anchor TopRight = new Anchor("TopRight");
    }
    public static class CWindow
    {
        public static readonly string COLOR_GUI_GRAY = "gray";
        public static readonly string COLOR_GUI_YELLOW = "yellow";
    }
}
namespace Sang.Window.Title
{
    public sealed class WindowTitleFooter
    {
        public void Draw()
        {
            Sang.Gfx.Fonts.Draw(0, Program.VersionString, CAnchor.BotLeft.Offset(0, 42), CWindow.COLOR_GUI_GRAY, .75f, 0);
        }
    }
}
