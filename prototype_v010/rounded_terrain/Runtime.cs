using System;
using System.IO;
using System.Web.Script.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Sang.Gfx;
using Sang.Voxel;

namespace HollowStar {
// Called once per solid mesh construction, never from the frame update loop.
public static class RoundedTerrain {
    public static int BatchVertices(int remaining,int indexCount) {
        if(remaining<0 || remaining%4!=0 || indexCount<6)throw new ArgumentOutOfRangeException();
        return Math.Min(remaining,Math.Min(65536,indexCount/6*4));
    }
    public static void Draw(GraphicsDevice device,PrimitiveType primitiveType,int baseVertex,int minVertexIndex,int numVertices,int startIndex,int primitiveCount,bool campaign) {
        if(!campaign || primitiveType!=PrimitiveType.TriangleList || minVertexIndex!=0 || startIndex!=0 || numVertices%4!=0 || primitiveCount!=numVertices/2) {
            device.DrawIndexedPrimitives(primitiveType,baseVertex,minVertexIndex,numVertices,startIndex,primitiveCount);return;
        }
        int consumed=0,indexCount=device.Indices.IndexCount;
        while(consumed<numVertices) {
            int batch=BatchVertices(numVertices-consumed,indexCount);
            device.DrawIndexedPrimitives(primitiveType,baseVertex+consumed,0,batch,0,batch/2);
            consumed+=batch;
        }
    }
    public sealed class Config { public int schema; public int[][] cells;public int[][] full_cells;public int[] lookup; }
    static readonly Config Atlas = Load();
    static Config Load() {
        try {
            var path=Path.Combine(Path.GetDirectoryName(typeof(RoundedTerrain).Assembly.Location),"HollowStar.RoundedTerrain.json");
            var c=new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(path));
            if(c.schema!=3 || c.cells==null || c.cells.Length<1 || c.cells.Length>144 || c.lookup==null || c.lookup.Length!=1024 || c.full_cells==null || c.full_cells.Length!=32) return null;
            foreach(var p in c.cells) if(p==null || p.Length!=2 || p[0]<0 || p[0]>=24 || p[1]<0 || p[1]>=24) return null;
            foreach(var p in c.full_cells) if(p==null || p.Length!=2 || p[0]<0 || p[0]>=24 || p[1]<0 || p[1]>=24) return null;
            foreach(int slot in c.lookup)if(slot<0||slot>=c.cells.Length*4)return null;
            return c;
        } catch { return null; }
    }
    public static int SurfaceVariant(int x,int z) {
        unchecked { uint n=(uint)x*73856093u^(uint)z*19349663u;n^=n>>16;n*=0x7feb352du;n^=n>>15;n*=0x846ca68bu;n^=n>>16;return (int)(n&3); }
    }
    public static int SkinSlot(int id,int x,int z) {
        int own=Ground(id),v=SurfaceVariant(x,z);if(own>=0)return own*4+v;
        switch(id){case 2:return 16+(v&1);case 19:return 18+(v&1);case 24:return 20+(v&1);case 34:return 22+(v&1);case 68:return 24+(v&1);case 119:return 26+(v&1);case 122:return 28+(v&1);case 28:return 30+(v&1);default:return -1;}
    }
    static void FullSkin(VoxelVertex[] verts,int start,int slot) {
        var cell=Atlas.full_cells[slot];
        var uv=new Vector2((cell[0]*18+1)/432f,(cell[1]*18+1)/432f);
        var v=verts[start];v.TextureCoordinate=uv;verts[start]=v;
        v=verts[start+1];v.TextureCoordinate=uv+new Vector2(16/432f,0);verts[start+1]=v;
        v=verts[start+2];v.TextureCoordinate=uv+new Vector2(0,16/432f);verts[start+2]=v;
        v=verts[start+3];v.TextureCoordinate=uv+new Vector2(16/432f,16/432f);verts[start+3]=v;
    }
    public static int Ground(int id) {
        switch(id) {
            case 1:return 0;
            case 17:case 218:
            case 60:case 66:case 67:case 69:case 75:case 103:case 105:case 106:case 107:case 109:case 111:case 113:case 114:case 115:case 117:
            case 118:case 120:case 123:case 124:case 125:case 127:case 128:case 131:case 135:case 137:case 138:case 139:case 144:case 145:case 148:return 1;
            case 20:return 2;
            case 21:return 3;
            default:return -1;
        }
    }
    static int Neighbor(VoxelInstance[,,] r,int x,int z,int fallback) {
        int g=Ground(r[x,1,z].TypeID);
        // Never bleed across a cliff, constructed surface, or over a raised neighbor.
        if(g<0 || CVoxel.TYPES[r[x,2,z].TypeID].OccludesGeometry) return fallback;
        return g;
    }
    static VoxelVertex Interpolate(VoxelVertex a,VoxelVertex b,VoxelVertex c,VoxelVertex d,float x,float z) {
        var result=a;
        result.Position=Vector3.Lerp(Vector3.Lerp(a.Position,b.Position,x),Vector3.Lerp(c.Position,d.Position,x),z);
        result.Color=Color.Lerp(Color.Lerp(a.Color,b.Color,x),Color.Lerp(c.Color,d.Color,x),z);
        return result;
    }
    public static int Build(int triangles,Array vertexArray,ref int count,Vector3 offset,Array regionArray) {
        var verts=vertexArray as VoxelVertex[];var r=regionArray as VoxelInstance[,,];
        // Native campaign identity is evaluated by the injected call site.
        if(Atlas==null || verts==null || r==null || r.GetLength(0)!=3 || r.GetLength(1)!=3 || r.GetLength(2)!=3 || count<4) return triangles;
        int own=Ground(r[1,1,1].TypeID),skin=SkinSlot(r[1,1,1].TypeID,(int)Math.Floor(offset.X),(int)Math.Floor(offset.Z));if(own<0&&skin<0)return triangles;
        int start=count-4;
        var a=verts[start];var b=verts[start+1];var c=verts[start+2];var d=verts[start+3];
        // Stock Solid.Build emits the top last as (0,0),(1,0),(0,1),(1,1).
        // Exact shape guard also covers an occluded top and all early returns.
        if(a.Position!=offset+new Vector3(0,1,0) || b.Position!=offset+new Vector3(1,1,0) || c.Position!=offset+new Vector3(0,1,1) || d.Position!=offset+new Vector3(1,1,1))return triangles;
        if(own<0){FullSkin(verts,start,skin);return triangles;}
        int left=Neighbor(r,0,1,own),right=Neighbor(r,2,1,own),north=Neighbor(r,1,0,own),south=Neighbor(r,1,2,own);
        int nw=Neighbor(r,0,0,own),ne=Neighbor(r,2,0,own),sw=Neighbor(r,0,2,own),se=Neighbor(r,2,2,own);
        if(left==own && right==own && north==own && south==own && nw==own && ne==own && sw==own && se==own) {
            FullSkin(verts,start,skin);return triangles;
        }
        if(count+12>verts.Length)return triangles;
        // Per-call locals only: region meshes may be built on several workers.
        for(int qz=0;qz<2;qz++)for(int qx=0;qx<2;qx++) {
            int h=qx==0?left:right,v=qz==0?north:south,diag=qz==0?(qx==0?nw:ne):(qx==0?sw:se);
            int code=own+4*h+16*v+64*diag;int slot=Atlas.lookup[(qz*2+qx)*256+code];var cell=Atlas.cells[slot/4];int packed=slot%4;
            for(int iz=0;iz<2;iz++)for(int ix=0;ix<2;ix++) {
                float x=(qx+ix)*.5f,z=(qz+iz)*.5f;
                var vertex=Interpolate(a,b,c,d,x,z);
                // Quarter is authored center-outward. Tiny inset keeps point/linear
                // samplers inside its packed eight-pixel rectangle.
                float tx=(qx==0?1-ix:ix),tz=(qz==0?1-iz:iz);
                float u=cell[0]*18+1+(packed%2)*8+.001f+tx*7.998f;
                float vv=cell[1]*18+1+(packed/2)*8+.001f+tz*7.998f;
                vertex.TextureCoordinate=new Vector2(u/432f,vv/432f);
                verts[start++]=vertex;
            }
        }
        count+=12;return triangles+6;
    }
}
}
