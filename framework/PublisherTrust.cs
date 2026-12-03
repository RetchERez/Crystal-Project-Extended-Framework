using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ExtendedFramework.Launcher
{
    public static class PublisherTrust
    {
        public static string Normalize(string key)
        {
            if(key==null||key.Length>16384||key.Contains("<D>"))throw new InvalidDataException("Provide only the publisher's public key, never its private key.");
            using(var rsa=new RSACryptoServiceProvider()) {rsa.PersistKeyInCsp=false;rsa.FromXmlString(key);if(rsa.KeySize<2048)throw new InvalidDataException("Publisher keys require at least 2048 bits.");return rsa.ToXmlString(false);}
        }
        public static string Fingerprint(string key) {return Files.Hash(Encoding.UTF8.GetBytes(Normalize(key)));}
        public static List<string> Keys(string root)
        {
            var keys=new List<string>{TrustedKey.PublicXml};var dir=Files.Relative(root,"TrustedPublishers");
            if(Directory.Exists(dir))foreach(var path in Directory.GetFiles(dir,"*.xml").Take(256)) {Files.RegularPath(path);keys.Add(Normalize(File.ReadAllText(path)));}
            return keys;
        }
        public static string Import(string root,string file)
        {Files.RegularPath(file);var key=Normalize(File.ReadAllText(file));var id=Fingerprint(key);Files.AtomicText(Files.Relative(root,"TrustedPublishers/"+id+".xml"),key);return id;}
        public static string PublicKeyFor(string fingerprint,string root)
        {return Keys(root).First(k=>Fingerprint(k)==fingerprint);}
    }
}
