using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ExtendedFramework.Launcher
{
    // The recipe contains only our authored geometry, biome IDs and chart data.
    // Native archives/indices are constructed here, on the owner's computer.
    public static class WorldRecipe
    {
        static byte[] Data(BinaryReader reader,int limit)
        { int size=reader.ReadInt32();if(size<0||size>limit)throw new InvalidDataException("World recipe record exceeds its limit.");var b=reader.ReadBytes(size);if(b.Length!=size)throw new EndOfStreamException();return b; }
        static int Count(BinaryReader reader,int maximum)
        { int n=reader.ReadInt32();if(n<0||n>maximum)throw new InvalidDataException("Invalid world recipe count.");return n; }
        static void Entry(ZipArchive zip,string name,byte[] bytes)
        {
            var e=zip.CreateEntry(name,CompressionLevel.Optimal);e.LastWriteTime=new DateTimeOffset(2026,11,12,0,0,0,TimeSpan.Zero);
            using(var s=e.Open())s.Write(bytes,0,bytes.Length);
        }
        public static void Build(byte[] recipe,string output)
        {
            using(var source=new MemoryStream(recipe))
            using(var compressed=new DeflateStream(source,CompressionMode.Decompress))
            using(var reader=new BinaryReader(compressed))
            using(var payload=new MemoryStream())
            using(var index=new MemoryStream())
            {
                if(Encoding.ASCII.GetString(reader.ReadBytes(8))!="HSGEOM1\0")throw new InvalidDataException("Invalid authored world recipe.");
                byte[] config=Data(reader,65536);int chunks=Count(reader,10000);
                var coords=new HashSet<string>();
                using(var ix=new BinaryWriter(index,Encoding.UTF8,true))
                for(int i=0;i<chunks;i++)
                {
                    int x=reader.ReadInt32(),z=reader.ReadInt32();
                    if(x<0||x>255||z<0||z>255||!coords.Add(x+","+z))throw new InvalidDataException("Invalid world chunk coordinate.");
                    int layers=Count(reader,32);var layerIds=new HashSet<int>();
                    using(var chunk=new MemoryStream())
                    {
                        using(var zip=new ZipArchive(chunk,ZipArchiveMode.Create,true))
                        for(int j=0;j<layers;j++)
                        {
                            int layer=reader.ReadInt32();if(layer<0||layer>31||!layerIds.Add(layer))throw new InvalidDataException("Invalid world layer.");
                            byte[] biomes=reader.ReadBytes(8);if(biomes.Length!=8)throw new EndOfStreamException();
                            int runs=Count(reader,4096),n=0;var words=new uint[4096];bool solid=false;
                            for(int r=0;r<runs;r++)
                            {
                                int length=reader.ReadInt32();uint word=reader.ReadUInt32();
                                if(length<1||n+length>4096)throw new InvalidDataException("World run is out of bounds.");
                                if((word&255)!=0)solid=true;for(int k=0;k<length;k++)words[n++]=word;
                            }
                            if(n!=4096)throw new InvalidDataException("World layer is incomplete.");
                            using(var data=new MemoryStream())using(var writer=new BinaryWriter(data))
                            {writer.Write((byte)7);writer.Write(solid?-1:0);writer.Write(biomes);foreach(var w in words)writer.Write(w);Entry(zip,"y"+layer+".dat",data.ToArray());}
                        }
                        var bytes=chunk.ToArray();if(payload.Length+bytes.Length>256L*1024*1024)throw new InvalidDataException("World payload is too large.");
                        ix.Write(x);ix.Write(z);ix.Write((int)payload.Length);ix.Write(bytes.Length);payload.Write(bytes,0,bytes.Length);
                    }
                }
                using(var archive=new MemoryStream())
                {
                    using(var zip=new ZipArchive(archive,ZipArchiveMode.Create,true))
                    {
                        using(var record=new MemoryStream())using(var writer=new BinaryWriter(record))
                        {
                            writer.Write(config.Length);writer.Write(config);writer.Write(0);writer.Write(chunks);writer.Write(index.ToArray());
                            writer.Write((int)record.Position);writer.Write((int)payload.Length);writer.Write(payload.ToArray());
                            Entry(zip,Path.GetFileName(output),record.ToArray());
                        }
                        int maps=Count(reader,20000);var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        for(int i=0;i<maps;i++)
                        {
                            var name=Encoding.UTF8.GetString(Data(reader,1024));
                            Files.Relative(Path.GetTempPath(),name);
                            if(!name.StartsWith("map/",StringComparison.Ordinal)||!names.Add(name))throw new InvalidDataException("Invalid authored chart path.");
                            Entry(zip,name,Data(reader,65536));
                        }
                    }
                    if(reader.BaseStream.ReadByte()!=-1)throw new InvalidDataException("Trailing world recipe data.");
                    using(var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {file.WriteByte(5);file.WriteByte(0);archive.Position=0;archive.CopyTo(file);}
                }
            }
        }
    }
}
