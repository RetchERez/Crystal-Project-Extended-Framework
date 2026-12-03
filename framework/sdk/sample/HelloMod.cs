using ExtendedFramework;

namespace ExampleHello
{
    // Original sample: records lifecycle callbacks only; changes no game state.
    public sealed class HelloMod : IExtendedMod
    {
        public void Initialize(IModContext context)
        {
            int frames = 0;
            context.Log("Hello initialized: " + context.Title + "; active packages=" + context.ActiveMods.Count);
            context.GameReady += delegate
            {
                context.Log("GameReady: " + context.GameAssembly.GetName().Name);
            };
            context.Frame += delegate
            {
                frames++;
                if(frames == 1) context.Log("First Frame callback received.");
            };
        }
    }
}
