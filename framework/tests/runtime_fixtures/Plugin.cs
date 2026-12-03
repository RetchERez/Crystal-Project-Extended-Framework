using System;
using System.Linq;
using ExtendedFramework;
namespace Example
{
    public sealed class Plugin : IExtendedMod
    {
        public void Initialize(IModContext context)
        {
            context.Log("INIT:" + context.Id + ":" + string.Join(",", context.ActiveMods.Select(m => m.Id)));
            if (context.Id == "fail-init") throw new Exception("intentional init failure");
            if (context.Title.Length == 0 || !System.IO.Path.IsPathRooted(context.ProfileDirectory))
                throw new Exception("invalid context");
            System.IO.File.WriteAllText(System.IO.Path.Combine(context.ProfileDirectory, "proof.txt"), context.Id);
            var field = context.GameAssembly.GetType("Program").GetField("Value");
            field.SetValue(null, (string)field.GetValue(null) + "|" + context.Id);
            context.GameReady += () => context.Log("READY:" + context.Id);
            context.Frame += () => {
                context.Log("FRAME:" + context.Id);
                if (context.Id == "fail-frame") throw new Exception("intentional callback failure");
            };
        }
    }
}
