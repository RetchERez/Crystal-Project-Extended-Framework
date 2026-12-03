using System;
using System.IO;
using System.Security.Cryptography;
using CrystalProjectExtension;

namespace CrystalProjectExtension
{
    // WorldRecipe needs only this path validator, not the campaign loader.
    static class Files
    {
        public static string Relative(string root, string name)
        {
            if(string.IsNullOrEmpty(name) || name.Contains("\\") || name.Contains(":"))
                throw new InvalidDataException("Unsafe recipe path");
            foreach(var part in name.Split('/'))
                if(part == "" || part == "." || part == ".." || part.EndsWith(".") || part.EndsWith(" ") ||
                   part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                   System.Text.RegularExpressions.Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    throw new InvalidDataException("Unsafe recipe path");
            var result = Path.GetFullPath(Path.Combine(root, name));
            if(!result.StartsWith(Path.GetFullPath(root).TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Recipe escaped its directory");
            return result;
        }
    }
}

// Standalone author helper. It has no framework publisher identity.
static class BuildSigner
{
    static int Main(string[] args)
    {
        try
        {
            if(args[0] == "key")
            {
                using(var rsa = new RSACryptoServiceProvider(3072))
                {
                    rsa.PersistKeyInCsp = false;
                    using(var file = new StreamWriter(new FileStream(args[1], FileMode.CreateNew)))
                        file.Write(rsa.ToXmlString(true));
                    using(var file = new StreamWriter(new FileStream(args[2], FileMode.CreateNew)))
                        file.Write(rsa.ToXmlString(false));
                }
            }
            else if(args[0] == "sign")
            {
                using(var rsa = new RSACryptoServiceProvider())
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(File.ReadAllText(args[1]));
                    File.WriteAllBytes(args[3], rsa.SignData(File.ReadAllBytes(args[2]), CryptoConfig.MapNameToOID("SHA256")));
                }
            }
            else if(args[0] == "world") WorldRecipe.Build(File.ReadAllBytes(args[1]), args[2]);
            else throw new ArgumentException("Unknown author operation");
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }
}
