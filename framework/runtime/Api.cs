using System;
using System.Collections.Generic;
using System.Reflection;

namespace ExtendedFramework
{
    public interface IExtendedMod
    {
        void Initialize(IModContext context);
    }

    public interface IModContext
    {
        string Id { get; }
        string Title { get; }
        string ProfileDirectory { get; }
        Assembly GameAssembly { get; }
        IReadOnlyList<ModInfo> ActiveMods { get; }
        void Log(string message);
        event Action GameReady;
        event Action Frame;
    }

    public sealed class ModInfo
    {
        public string Id { get; private set; }
        public string Title { get; private set; }
        public string Version { get; private set; }

        public ModInfo(string id, string title, string version)
        {
            Id = id; Title = title; Version = version;
        }
    }
}
