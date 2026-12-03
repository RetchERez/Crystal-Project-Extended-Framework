// Actual decoded world, native materials and native cutaway. By RetchERezzed.
using System;
using System.Collections;
using System.Linq;

partial class NativeSeamlessWorld
{
    static void CheckOutdoors(object authored,string reportPath)
    {
        var tokenType=jsonConvert.Assembly.GetType("Newtonsoft.Json.Linq.JObject");
        object report=tokenType.GetMethod("Parse",new[]{typeof(string)}).Invoke(null,new object[]{System.IO.File.ReadAllText(reportPath)});
        Func<object,string,object> get=(o,k)=>o.GetType().GetProperty("Item",new[]{typeof(object)}).GetValue(o,new object[]{k});
        Func<object,int[]> point=o=>((IEnumerable)o).Cast<object>().Select(v=>Convert.ToInt32(v.ToString())).ToArray();
        var design=get(report,"outdoor_exploration");
        Check(design!=null,"Final world lacks outdoor discovery metadata");
        var sparks=Rows(authored,"Entities").Where(e=>R(e,"SparkData")!=null).Select(e=>R(e,"Coord")).ToArray();
        int views=0,places=0,steps=0,lanes=0;
        Action<int[],string> clearView=(p,label)=>
        {
            int group;NativeCeiling(p,out group);int blocked=0;
            foreach(double offset in new[]{-.5,0,.5})
            {
                bool hit=false;
                for(int n=1;n<=48;n++)
                {
                    double d=n/4.0;var v=Voxel((int)Math.Floor(p[0]+.5+offset),(int)Math.Floor(p[1]+.75+d*Math.Tan(56*Math.PI/180)),(int)Math.Floor(p[2]+.5+d));
                    if(!Solid(v))continue;
                    if(group>0&&(bool)Call(v.GetType(),v,"GetIndoorFlag")&&(bool)Call(v.GetType(),v,"GetIndoorMesh"))continue;
                    hit=true;break;
                }
                if(hit)blocked++;views++;
            }
            Check(blocked<3,"New outdoor view hidden: "+label+" at "+string.Join(",",p));
        };
        Func<int,int,int,bool> walk=(x,y,z)=>
        {
            int body=N(Voxel(x,y,z),"TypeID");
            return (body==0||body==112||body==216||body==217||body==170||body==250||body==251||body==252)&&Solid(Voxel(x,y-1,z))&&!Solid(Voxel(x,y+1,z));
        };
        var natural=get(report,"natural_hops");
        Check(natural!=null,"Final world lacks the declared natural hops");
        var gapIndices=new System.Collections.Generic.Dictionary<string,System.Collections.Generic.HashSet<int>>();
        var gapPoints=new System.Collections.Generic.Dictionary<string,int[][]>();
        int hopCount=0,bankFloors=0,voidColumns=0;
        foreach(var hop in (IEnumerable)get(natural,"hops"))
        {
            string region=get(hop,"region").ToString();var gap=point(get(hop,"gap_rect"));
            var indices=point(get(hop,"loop_gap_indices"));
            Check(indices.Length==2&&indices[1]==indices[0]+1,"Natural hop gap indices are not one two-tile span");
            Check(!gapIndices.ContainsKey(region),"More than one natural hop in a regional circuit");
            gapIndices[region]=new System.Collections.Generic.HashSet<int>(indices);
            var takeoff=point(get(hop,"takeoff"));var landing=point(get(hop,"landing"));
            int dx=(landing[0]-takeoff[0])/3,dz=(landing[2]-takeoff[2])/3;
            Check(Math.Abs(dx)+Math.Abs(dz)==1&&landing[0]-takeoff[0]==3*dx&&landing[2]-takeoff[2]==3*dz&&takeoff[1]==landing[1],"Natural hop is not one straight two-tile gap");
            gapPoints[region]=new[]{new[]{takeoff[0]+dx,takeoff[1],takeoff[2]+dz},new[]{takeoff[0]+2*dx,takeoff[1],takeoff[2]+2*dz}};
            foreach(var bankToken in (IEnumerable)get(hop,"platform_rectangles"))
            {
                var bank=point(bankToken);Check(bank[2]-bank[0]+1>=7&&bank[3]-bank[1]+1>=7,"Natural hop bank is cramped");
                for(int x=bank[0];x<=bank[2];x++)for(int z=bank[1];z<=bank[3];z++)
                {Check(walk(x,takeoff[1],z),"Natural hop bank has blocked native support/headroom");bankFloors++;}
            }
            int plane=Convert.ToInt32(get(hop,"plane_y").ToString());
            for(int x=gap[0];x<=gap[2];x++)for(int z=gap[1];z<=gap[3];z++)
            {
                Check(N(Voxel(x,plane,z),"TypeID")==249&&!Solid(Voxel(x,plane,z)),"Natural pit is not native black noncolliding void");
                Check(!Solid(Voxel(x,takeoff[1]-1,z))&&!Solid(Voxel(x,takeoff[1],z)),"Declared natural gap was silently filled");voidColumns++;
            }
            clearView(takeoff,region+" takeoff");clearView(landing,region+" landing");hopCount++;
        }
        var budget=get(natural,"route_budget");
        Check(hopCount==4&&Convert.ToInt32(get(budget,"authored_routes").ToString())==35&&Convert.ToInt32(get(budget,"routes_with_jumps").ToString())==7&&Math.Abs(Convert.ToDouble(get(budget,"ratio").ToString())-.2)<.00001,"Declared jumping route budget changed");
        foreach(var place in (IEnumerable)get(design,"discoveries"))
        {
            string label=get(place,"name").ToString();var p=point(get(place,"point"));var reward=point(get(place,"reward_point"));
            Check(walk(p[0],p[1],p[2])&&walk(reward[0],reward[1],reward[2]),"Discovery floor missing "+label);
            int id=Convert.ToInt32(get(place,"existing_cache_entity_id").ToString());var cache=Rows(authored,"Entities").Single(e=>N(e,"ID")==id);
            Check("XYZ".Select(a=>N(R(cache,"Coord"),a.ToString())).SequenceEqual(reward),"Discovery reward not moved "+label);
            Check(sparks.All(s=>Math.Abs(N(s,"Y")-p[1])>2||Math.Pow(N(s,"X")-p[0],2)+Math.Pow(N(s,"Z")-p[2],2)>144),"Discovery rest pocket contains wildlife "+label);
            clearView(p,label);clearView(reward,label+" reward");places++;
        }
        int loops=0;
        foreach(var prop in (IEnumerable)get(design,"regions"))
        {
            string region=R(prop,"Name").ToString();var data=R(prop,"Value");
            foreach(string key in new[]{"loop","shortcut"})
            {
                var path=((IEnumerable)get(data,key)).Cast<object>().Select(point).ToArray();
                System.Collections.Generic.HashSet<int> declared;
                if(key!="loop"||!gapIndices.TryGetValue(region,out declared))declared=new System.Collections.Generic.HashSet<int>();
                if(key=="loop")Check(path[0].SequenceEqual(path[path.Length-1]),"Outdoor circuit not closed");
                for(int i=0;i<path.Length;i++)
                {
                    var p=path[i];bool inGap=declared.Contains(i);
                    if(inGap)Check(gapPoints[region].Any(q=>q.SequenceEqual(p)),"Route waiver does not match the actual declared gap coordinates");
                    else Check(walk(p[0],p[1],p[2]),"Outdoor native walking floor "+region+" "+string.Join(",",p));
                    if(i>0)
                    {
                        var a=path[i-1];int dx=p[0]-a[0],dz=p[2]-a[2],dy=p[1]-a[1];
                        Check(Math.Abs(dx)+Math.Abs(dz)==1&&Math.Abs(dy)<=1,"Outdoor circuit discontinuity");
                        if(inGap||declared.Contains(i-1)){Check(dy==0,"Natural hop crosses an undeclared height change");continue;}
                        if(dy!=0)
                        {
                            var low=dy<0?p:a;var tread=Voxel(low[0],low[1],low[2]);int face=(N(tread,"Params")>>4)&3;
                            Check(new[]{112,170,216,217,250,251,252}.Contains(N(tread,"TypeID")),"Outdoor slope lacks native stair");
                            Check(new[]{0,1,0,-1}[face]==(dy<0?-dx:dx)&&new[]{-1,0,1,0}[face]==(dy<0?-dz:dz),"Outdoor stair faces wrong way");
                        }
                        for(int side=-1;side<=1;side++)
                        {
                            int x=p[0]-dz*side,z=p[2]+dx*side;
                            Check(new[]{0,-1,1}.Any(offset=>walk(x,p[1]+offset,z)),"Outdoor trail loses its three native walking lanes at "+x+","+p[1]+","+z);lanes++;
                        }
                        steps++;
                    }
                    if(!inGap&&i%8==0)clearView(p,region+" "+key);
                }
            }
            loops++;
        }
        Check(places==24&&loops==8,"Outdoor discovery/circuit count changed");
        Console.WriteLine("PASS native4declared natural hops, "+bankFloors+" broad bank floors and "+voidColumns+" black pit columns; all other circuit/shortcut cells retain walking checks;7of35routes contain jumps");
        Console.WriteLine("PASS native24discovery floors/reward relocations/quiet pockets;8circuits+8shortcuts, "+steps+" centerline steps, "+lanes+" lateral support checks, "+views+" default-view rays");
        var landscape=get(report,"landscape_landmarks");
        Check(landscape!=null,"Final world lacks the waterfall/log landscape stage");
        Check(Convert.ToDouble(get(landscape,"outdoor_elevation_ratio").ToString())<=.25,"Landscape exceeded the elevation budget");
        int naturalPaths=0,naturalSteps=0,water=0;bool logFound=false;
        foreach(var feature in (IEnumerable)get(landscape,"features"))
        {
            string name=get(feature,"name").ToString();
            foreach(var pathProperty in (IEnumerable)get(feature,"paths"))
            {
                string label=name+" "+R(pathProperty,"Name");
                var path=((IEnumerable)R(pathProperty,"Value")).Cast<object>().Select(point).ToArray();
                for(int i=0;i<path.Length;i++)
                {
                    var p=path[i];Check(walk(p[0],p[1],p[2]),"Natural route has no native walking clearance: "+label);
                    clearView(p,label);
                    if(i==0)continue;
                    var a=path[i-1];int dx=p[0]-a[0],dy=p[1]-a[1],dz=p[2]-a[2];
                    Check(Math.Abs(dx)+Math.Abs(dz)==1&&Math.Abs(dy)<=1,"Natural route requires a jump: "+label);
                    if(dy!=0)
                    {
                        var lower=dy<0?p:a;var tread=Voxel(lower[0],lower[1],lower[2]);int face=(N(tread,"Params")>>4)&3;
                        Check(new[]{112,170,216,217,250,251,252}.Contains(N(tread,"TypeID")),"Natural route lacks a real native stair");
                        Check(new[]{0,1,0,-1}[face]==(dy<0?-dx:dx)&&new[]{-1,0,1,0}[face]==(dy<0?-dz:dz),"Natural route stair faces the wrong way");
                    }
                    for(int side=-2;side<=2;side++)Check(walk(p[0]-dz*side,p[1],p[2]+dx*side),"Natural route is not five lanes wide: "+label);
                    naturalSteps++;
                }
                naturalPaths++;
            }
            if(get(feature,"kind").ToString()!="log_waterfall")continue;
            logFound=true;var liquid=voxelTypes.GetValue(246);
            Check((bool)R(liquid,"IsWater")&&(bool)R(liquid,"IsLiquid")&&!(bool)R(liquid,"Collides"),"Waterfall is not native liquid water");
            foreach(var token in (IEnumerable)get(get(feature,"waterfall"),"water_voxels"))
            {
                var p=point(token);Check(N(Voxel(p[0],p[1],p[2]),"TypeID")==246,"Waterfall source/sheet/basin lost native water");water++;
            }
            foreach(var token in (IEnumerable)get(get(feature,"log"),"bark_voxels"))
            {
                var p=point(token);Check(N(Voxel(p[0],p[1],p[2]),"TypeID")==49&&Solid(Voxel(p[0],p[1],p[2])),"Fallen log is not solid native bark");
            }
        }
        Check(logFound&&naturalPaths>=3&&water>30,"Missing connected waterfall/log routes");
        Console.WriteLine("PASS native waterfall/log landscape: "+naturalPaths+" walking paths, "+naturalSteps+" steps with five lanes, "+water+" actual liquid voxels; dry recovery and camera clearance");
        var secrets=get(report,"world_secrets");
        Check(secrets!=null,"Final world lacks the additional secret spaces");
        int secretCount=0,secretFloors=0,secretTreads=0,wellColumns=0;
        foreach(var secret in (IEnumerable)get(secrets,"secrets"))
        {
            string name=get(secret,"name").ToString();var room=get(secret,"room");
            Check(Convert.ToInt32(get(room,"clear_width").ToString())>=7&&Convert.ToInt32(get(room,"clear_depth").ToString())>=7,"Secret room is cramped: "+name);
            foreach(var token in (IEnumerable)get(secret,"walkable_floor"))
            {
                var p=point(token);Check(walk(p[0],p[1],p[2]),"Secret native floor/headroom blocked: "+name+" "+string.Join(",",p));
                clearView(p,name);secretFloors++;
            }
            foreach(var property in (IEnumerable)get(secret,"paths"))
            {
                var path=((IEnumerable)R(property,"Value")).Cast<object>().Select(point).ToArray();
                for(int i=1;i<path.Length;i++)
                {
                    var a=path[i-1];var p=path[i];int dx=p[0]-a[0],dy=p[1]-a[1],dz=p[2]-a[2];
                    Check(Math.Abs(dx)+Math.Abs(dz)==1&&Math.Abs(dy)<=1,"Secret exit requires a jump");
                    for(int side=-1;side<=1;side++)
                    {
                        Check(walk(p[0]-dz*side,p[1],p[2]+dx*side)&&walk(a[0]-dz*side,a[1],a[2]+dx*side),"Secret exit lost three walking lanes: "+name);
                        if(dy==0)continue;
                        var low=dy<0?p:a;var tread=Voxel(low[0]-dz*side,low[1],low[2]+dx*side);int face=(N(tread,"Params")>>4)&3;
                        Check(new[]{112,170,216,217,250,251,252}.Contains(N(tread,"TypeID")),"Secret rise lacks native partial stairs");
                        Check(new[]{0,1,0,-1}[face]==(dy<0?-dx:dx)&&new[]{-1,0,1,0}[face]==(dy<0?-dz:dz),"Secret exit stair faces the wrong direction");secretTreads++;
                    }
                }
            }
            var reward=point(get(secret,"reward_point"));int id=Convert.ToInt32(get(secret,"reward_entity_id").ToString());
            var cache=Rows(authored,"Entities").Single(e=>N(e,"ID")==id);
            Check("XYZ".Select(a=>N(R(cache,"Coord"),a.ToString())).SequenceEqual(reward),"Secret's existing chest was not relocated");
            var landing=point(get(secret,"landing"));
            Check(walk(landing[0],landing[1],landing[2]),"Secret landing has no support");
            if(get(secret,"kind").ToString()=="well")
            {
                var bounds=point(get(secret,"mouth_bounds_xz"));Check(bounds[2]-bounds[0]+1==3&&bounds[3]-bounds[1]+1==3,"Well shaft must be three by three");
                for(int x=bounds[0];x<=bounds[2];x++)for(int z=bounds[1];z<=bounds[3];z++)
                {
                    for(int y=landing[1]+2;y<=133;y++)Check(!Solid(Voxel(x,y,z)),"Well drop has an overhead solid blocker");wellColumns++;
                }
                Check(N(Voxel(landing[0],landing[1]-1,landing[2]),"TypeID")==119,"Well needs its dry lumber landing");
                Check(Convert.ToInt32(get(secret,"drop_tiles").ToString())==7,"Well drop height changed");
            }
            secretCount++;
        }
        Check(secretCount==3&&secretFloors>=300&&wellColumns==9,"Missing complete additional secrets");
        Console.WriteLine("PASS native three extra secrets: "+secretFloors+" decoded room/stair floors, "+secretTreads+" properly faced native risers, three-wide returns and nine clear well-shaft columns; existing chest IDs preserved");
    }
}
