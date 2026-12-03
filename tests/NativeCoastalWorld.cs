// Decoded final-world approach/loop checks. By RetchERezzed. No game entry point.
using System;
using System.Collections;
using System.Linq;

partial class NativeSeamlessWorld
{
    static partial void CheckCoastalWorld(object authored,string reportPath)
    {
        var tokenType=jsonConvert.Assembly.GetType("Newtonsoft.Json.Linq.JObject");
        object report=tokenType.GetMethod("Parse",new[]{typeof(string)}).Invoke(null,new object[]{System.IO.File.ReadAllText(reportPath)});
        Func<object,string,object> get=(o,k)=>o.GetType().GetProperty("Item",new[]{typeof(object)}).GetValue(o,new object[]{k});
        Func<object,int[]> point=o=>((IEnumerable)o).Cast<object>().Select(v=>Int32.Parse(v.ToString())).ToArray();
        var coast=get(report,"coastal_expansion");if(coast==null||coast.ToString()=="")return;
        Check(worldSize==1408,"Expanded native world is not1408square");
        Func<int[],bool> walk=p=>!Solid(Voxel(p[0],p[1]+1,p[2]))&&
            ((!Solid(Voxel(p[0],p[1],p[2]))&&Solid(Voxel(p[0],p[1]-1,p[2])))||new[]{112,170,216,217,250,251,252}.Contains(N(Voxel(p[0],p[1],p[2]),"TypeID")));
        int islands=0,landings=0,cells=0,steps=0;
        foreach(var island in (IEnumerable)get(coast,"islands"))
        {
            islands++;string name=get(island,"name").ToString();
            var paths=new System.Collections.Generic.List<int[][]>();
            paths.Add(((IEnumerable)get(island,"loop")).Cast<object>().Select(point).ToArray());
            foreach(var landing in (IEnumerable)get(island,"landings"))
            {paths.Add(((IEnumerable)get(landing,"path")).Cast<object>().Select(point).ToArray());landings++;}
            foreach(var path in paths)
            for(int i=0;i<path.Length;i++)
            {
                var p=path[i];Check(walk(p),"Native island walk/clearance failed "+name+" "+String.Join(",",p));cells++;
                if(i==0)continue;var a=path[i-1];int dx=p[0]-a[0],dy=p[1]-a[1],dz=p[2]-a[2];
                Check(Math.Abs(dx)+Math.Abs(dz)==1&&Math.Abs(dy)<=1,"Island route has a gap/jump "+name);
                if(dy!=0){var lower=dy>0?a:p;var tread=Voxel(lower[0],lower[1],lower[2]);Check(new[]{112,170,216,217,250,251,252}.Contains(N(tread,"TypeID")),"Island rise lacks real native ramp "+name);}
                steps++;
            }
            foreach(var site in (IEnumerable)get(island,"discoveries"))Check(walk(point(get(site,"point"))),"Discovery point is obstructed "+name);
        }
        Check(islands==5&&landings==10,"Missing island/beach approach");
        Console.WriteLine("PASS native1408square coastal world:5islands,10landings,"+cells+"decoded route cells/"+steps+"cardinal steps, real native ramps and clear discovery anchors; no required jumping. No live swimming/camera claim.");
    }
}
