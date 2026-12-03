// Final binary contracts for the linked world. No game entry point. By RetchERezzed.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

partial class NativeSeamlessWorld
{
    static partial void CheckZonedWorld(object authored,string reportPath)
    {
        var jt=jsonConvert.Assembly.GetType("Newtonsoft.Json.Linq.JObject");
        var report=jt.GetMethod("Parse",new[]{typeof(string)}).Invoke(null,new object[]{System.IO.File.ReadAllText(reportPath)});
        Func<object,string,object> get=(o,k)=>o.GetType().GetProperty("Item",new[]{typeof(object)}).GetValue(o,new object[]{k});
        var zones=get(report,"world_zones");if(zones==null)return;
        Func<object,int[]> pt=o=>((IEnumerable)o).Cast<object>().Select(v=>Convert.ToInt32(v.ToString())).ToArray();
        Func<int[],bool> walk=p=>
        {
            int b=N(Voxel(p[0],p[1],p[2]),"TypeID");
            return (b==0||b==112||b==216||b==217||b==170||b==250||b==251||b==252)&&Solid(Voxel(p[0],p[1]-1,p[2]))&&!Solid(Voxel(p[0],p[1]+1,p[2]));
        };
        Action<int[],string> view=(p,label)=>
        {
            int group;NativeCeiling(p,out group);int blocked=0;
            foreach(double dx in new[]{-.5,0,.5})
            {
                bool hit=false;
                for(int i=1;i<=48;i++)
                {
                    double d=i/4.0;var v=Voxel((int)Math.Floor(p[0]+.5+dx),(int)Math.Floor(p[1]+.75+d*Math.Tan(56*Math.PI/180)),(int)Math.Floor(p[2]+.5+d));
                    if(!Solid(v))continue;
                    if(group>0&&(bool)Call(v.GetType(),v,"GetIndoorFlag")&&(bool)Call(v.GetType(),v,"GetIndoorMesh"))continue;
                    hit=true;break;
                }
                if(hit)blocked++;
            }
            Check(blocked<3,"Linked-world foreground hides "+label+" at "+string.Join(",",p));
        };
        var sources=Rows(authored,"Entities").ToDictionary(e=>N(e,"ID"));
        int floors=0,rooms=0,lights=0,chartCells=0,biomeCells=0,encounters=0;
        var collection=New(T("Map.VoxelMapCollection"));var local=(Array)R(collection,"_biomeMaps");
        foreach(var exp in (IEnumerable)get(get(report,"dungeon_expeditions"),"expeditions"))
        {
            string name=get(exp,"region").ToString();int biome=Resolve("Biomes",Convert.ToInt32(get(exp,"biome_id").ToString()));
            var map=local.GetValue(biome);Check(map!=null&&(bool)Call(map.GetType(),map,"LoadBinary",0),"Missing expedition chart "+name);
            var data=(Array)R(map,"Data");int ox=N(map,"OriginX"),oz=N(map,"OriginY");
            foreach(var point in (IEnumerable)get(exp,"walkable_floor"))
            {
                int[] p=pt(point);Check(walk(p),"Broken expedition floor "+name+":"+string.Join(",",p));floors++;
                int x=p[0]-ox,z=p[2]-oz;Check(x>=0&&z>=0&&x<data.GetLength(0)&&z<data.GetLength(1)&&N(data.GetValue(x,z),"TypeID")!=255,"Uncharted expedition room "+name+":"+string.Join(",",p));chartCells++;
                if(p[1]==105)
                {
                    var raw=(Array)R(Chunk(p[0]/16,p[1]/16,p[2]/16),"_biomeData");
                    int actual=Convert.ToInt32(raw.GetValue(p[0]%16/8,p[1]%16/8,p[2]%16/8));
                    Check(actual==biome,"Wrong native expedition octant "+name+":"+string.Join(",",p)+" -> "+actual+" expected "+biome);biomeCells++;
                }
            }
            foreach(var room in (IEnumerable)get(exp,"rooms"))
            {
                view(pt(get(room,"center")),name+" chamber");rooms++;
                foreach(var lamp in (IEnumerable)get(room,"native_lights"))
                {
                    var p=pt(get(lamp,"point"));var v=Voxel(p[0],p[1],p[2]);int id=N(v,"TypeID");
                    Check(id==Convert.ToInt32(get(lamp,"tile_id").ToString())&&(bool)R(voxelTypes.GetValue(id),"LightSource"),"Invalid native regional lamp");
                    Check(Solid(Voxel(p[0],p[1]-1,p[2])),"Unsupported regional lamp");lights++;
                }
            }
            foreach(var e in (IEnumerable)get(exp,"encounters")){view(pt(get(e,"point")),name+" encounter");encounters++;}
            view(pt(get(exp,"boss_point")),name+" Archdemon");
        }
        Check(rooms==96&&floors>=50000&&lights==192&&encounters==64,"Expedition content count mismatch");
        int pads=0,portalCount=0;
        foreach(var link in (IEnumerable)get(zones,"links"))
        {
            var p=pt(get(link,"arrival"));view(p,"section arrival");
            for(int x=-3;x<=3;x++)for(int z=-3;z<=3;z++){Check(walk(new[]{p[0]+x,p[1],p[2]+z}),"Unsafe section arrival pad");pads++;}
            portalCount++;
        }
        Check(portalCount==56,"Expected 28 paired road links");
        int branches=0,returnCells=0,waterCells=0;
        foreach(var branch in (IEnumerable)get(get(report,"mount_exploration"),"branches"))
        {
            var reward=pt(get(branch,"reward_point"));int id=Convert.ToInt32(get(branch,"reward_entity_id").ToString());
            var actual=R(sources[id],"Coord");Check(N(actual,"X")==reward[0]&&N(actual,"Y")==reward[1]&&N(actual,"Z")==reward[2],"Mount reward not at authored discovery");
            Check(walk(reward),"Mount discovery has no dry reward floor");view(reward,"mount reward");view(pt(get(branch,"entry")),"mount approach");
            foreach(var step in (IEnumerable)get(branch,"walking_return"))
            {
                var p=pt(step);Check(walk(p),"Mount branch return cannot be walked");returnCells++;
            }
            int surface=Convert.ToInt32(get(branch,"water_surface_y").ToString());
            var req=get(branch,"requires").ToString();
            int xa=req=="gliding"?991:19,xb=req=="gliding"?1004:34,za=req=="gliding"?427:582,zb=req=="gliding"?433:588;
            for(int x=xa;x<=xb;x++)for(int z=za;z<=zb;z++)for(int y=surface-7;y<=surface;y++)
            {
                var v=Voxel(x,y,z);int tile=N(v,"TypeID");Check(tile==246&&(bool)R(voxelTypes.GetValue(tile),"IsLiquid")&&!Solid(v),"Discovery gap lacks real deep water");waterCells++;
            }
            if(req=="gliding")
            {
                var r=pt(get(branch,"landing_rect"));Check(r[2]-r[0]+1>=13&&r[3]-r[1]+1>=7,"Glide landing is cramped");
                for(int x=r[0];x<=r[2];x++)for(int z=r[1];z<=r[3];z++)Check(walk(new[]{x,129,z}),"Glide landing obstructed");
            }
            branches++;
        }
        Check(branches==2,"Both swimming and gliding discoveries are required");
        Console.WriteLine("PASS native linked-world: "+floors+" supported dungeon floor positions / "+chartCells+" available chart cells / "+biomeCells+" matching deep biome cells;96 chambers,192 supported regional lights,64 encounter views;56 road arrivals/"+pads+" safe pad cells;2 mount discoveries/"+waterCells+" real deep-water cells/"+returnCells+" walk-back cells. Native GPU and play duration remain unobserved.");
    }
}
