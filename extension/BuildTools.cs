using System;
using System.IO;
using System.Security.Cryptography;
using CrystalProjectExtension;

class BuildTools
{
    static int Main(string[] args)
    {
        try
        {
            if(args[0]=="key")
            {
                using(var rsa=new RSACryptoServiceProvider(3072))
                {rsa.PersistKeyInCsp=false;if(!File.Exists(args[1]))File.WriteAllText(args[1],rsa.ToXmlString(true));
                    rsa.FromXmlString(File.ReadAllText(args[1]));File.WriteAllText(args[2],rsa.ToXmlString(false));}
            }
            else if(args[0]=="sign")
            {using(var rsa=new RSACryptoServiceProvider()){rsa.PersistKeyInCsp=false;rsa.FromXmlString(File.ReadAllText(args[1]));File.WriteAllBytes(args[3],rsa.SignData(File.ReadAllBytes(args[2]),CryptoConfig.MapNameToOID("SHA256")));}}
            else if(args[0]=="world")WorldRecipe.Build(File.ReadAllBytes(args[1]),args[2]);
            else if(args[0]=="delta")EngineDelta.Apply(args[1],File.ReadAllBytes(args[2]),args[3],long.Parse(args[4],System.Globalization.CultureInfo.InvariantCulture));
            else throw new ArgumentException("Unknown build operation.");
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
