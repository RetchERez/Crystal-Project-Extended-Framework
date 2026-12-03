// Uses native presets, mount application and sprite selection. Never enters the game.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

class NativeQuintarAppearance
{
    const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    static int Main(string[] args)
    {
        try { Run(args);return 0; }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
    static void Run(string[] args)
    {
        string data=Path.GetFullPath(args[1]);
        AppDomain.CurrentDomain.AssemblyResolve+=(_,r)=>Assembly.LoadFrom(Path.Combine(data,new AssemblyName(r.Name).Name+".dll"));
        var game=Assembly.LoadFrom(Path.GetFullPath(args[0]));
        Type T(string n)=>game.GetType("Sang."+n,true);
        FieldInfo F(Type t,string n)=>t.GetField(n,All)??throw new MissingFieldException(t.FullName,n);
        object R(object o,string n)
        {
            var f=o.GetType().GetField(n,All);if(f!=null)return f.GetValue(o);
            var p=o.GetType().GetProperty(n,All);if(p!=null)return p.GetValue(o,null);
            throw new MissingFieldException(o.GetType().FullName,n);
        }
        void W(object o,string n,object v)=>F(o.GetType(),n).SetValue(o,v);
        void S(string t,string n,object v)=>F(T(t),n).SetValue(null,v);
        object New(Type t)=>Activator.CreateInstance(t,true);
        object Blank(Type t)=>FormatterServices.GetUninitializedObject(t);
        object Call(Type t,object o,string n,params object[] v)=>t.GetMethods(All).Single(m=>m.Name==n&&m.GetParameters().Length==v.Length).Invoke(o,v);
        void Check(bool b,string m){if(!b)throw new InvalidOperationException(m);}
        var textureType=F(T("Field.PhysicsPreset"),"Texture").FieldType;
        var textures=(IDictionary)New(F(T("Gfx.Cache"),"_textures").FieldType);
        foreach(string name in new[]{"Actor/Animal_GoatB","Actor/Animal_OwlA","Actor/Animal_OwlA_Fly",
            "Actor/Animal_QuintarA","Actor/Animal_QuintarB","Actor/Animal_QuintarC","Actor/Animal_QuintarD",
            "Actor/Animal_QuintarE","Actor/Animal_QuintarF","Actor/Animal_QuintarG","Actor/Animal_QuintarGolden",
            "Actor/Animal_SalmonA_Mount","Actor/Animal_SalmonC_Mount","Actor/Animal_SalmonD_Mount","Actor/Animal_SalmonF_Mount"})
            textures.Add(name,Blank(textureType));
        S("Gfx.Cache","_textures",textures);
        Call(T("Field.CField"),null,"InitializePhysics");
        var presets=(Array)F(T("Field.CField"),"PHYS").GetValue(null);
        var snapshots=presets.Cast<object>().Select(p=>p.GetType().GetFields(All).ToDictionary(f=>f.Name,f=>f.GetValue(p))).ToArray();
        var json=Assembly.LoadFrom(Path.Combine(data,"Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
        var parse=json.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)});
        var serialize=json.GetMethod("SerializeObject",new[]{typeof(object)});
        var party=Blank(T("PartyData.Party"));var variables=New(T("PartyData.EntityVariableCollection"));W(party,"EntityVariables",variables);
        var mods=Blank(T("PartyData.ModsCollection"));var list=(IList)New(F(mods.GetType(),"_mods").FieldType);
        list.Add(parse.Invoke(null,new object[]{"{\"ID\":\"c9ae41e4-b58e-4979-a186-5e6bf667e4ac\"}",T("SangData.SangModHeader")}));
        W(mods,"_mods",list);W(party,"Mods",mods);S("SangServices","Party",party);
        S("SangServices","FieldState",Blank(T("Field.FieldState")));S("SangServices","DebugFlags",Blank(T("Dev.DebugFlags")));
        S("SangServices","UserData",Blank(T("PartyData.UserData")));
        var playerType=T("Field.Player");var bodyType=T("Field.PhysicsEntity");var mountType=T("Field.Enums.MountType");
        var common=T("Field.PhysicsPreset").GetFields(All).Where(f=>bodyType.GetField(f.Name,All)!=null).ToArray();
        int[] styles={1,8,10,11,12,13,14};
        object Player(int style)
        {
            var p=Blank(playerType);W(p,"Entity",Blank(bodyType));W(p,"_mountType",Enum.ToObject(mountType,-1));
            Call(playerType,p,"SetMountType",Enum.ToObject(mountType,style),true,true);return p;
        }
        void SamePhysics(object p,int expected)
        {
            var body=R(p,"Entity");foreach(var f in common)
                Check(Equals(f.GetValue(presets.GetValue(expected)),R(body,f.Name)),"Physics mismatch "+f.Name+" style="+Call(playerType,p,"GetMountType"));
        }
        foreach(int style in styles)
        {
            var p=Player(style);SamePhysics(p,14);var body=R(p,"Entity");
            Check(Convert.ToInt32(Call(playerType,p,"GetMountType"))==style,"Stored appearance replaced");
            Check(Convert.ToSingle(R(body,"GlideForce"))>-1,"No glide eligibility");
            Check(Convert.ToSingle(R(body,"Gravity_Air"))>0,"Quintar became hovering owl");
            Check(Convert.ToInt32(R(body,"SwimType"))==Convert.ToInt32(R(presets.GetValue(14),"SwimType")),"Swim eligibility differs");
            foreach(bool grounded in new[]{true,false})
            {
                W(body,"IsGrounded",grounded);
                var expected=R(presets.GetValue(style),grounded?"Texture":"TextureGlide")??R(presets.GetValue(style),"Texture");
                Check(expected!=null&&ReferenceEquals(Call(playerType,p,"GetMountTexture"),expected),"Wrong/missing ground or glide sprite style="+style);
            }
            foreach(int pressed in new[]{0,1})
            {
                W(p,"_tryJump",pressed);Call(playerType,p,"UpdateJumpStandard");
                Check(Convert.ToSingle(R(R(p,"_targetVel"),"Y"))==pressed,"Native jump-input path differs style="+style);
            }
            Call(variables.GetType(),variables,"SetGlobalFlag","THS_Quintar_Owned_"+style,true);
        }
        // Exercise the real normalized input, jump and force integration paths:
        // digital movement and analog-stick magnitude, both protagonist genders,
        // ground, falling/gliding and surface swimming, held/released jump.
        var voxelType=T("Voxel.VoxelType");S("Voxel.CVoxel","TYPES",Array.CreateInstance(voxelType,1));
        var reference=new Dictionary<string,object[]>();
        object Vec(Type t,float x,float y,float z=0){var v=New(t);W(v,"X",x);W(v,"Y",y);if(t.GetField("Z",All)!=null)W(v,"Z",z);return v;}
        foreach(int style in new[]{14,1,8,10,11,12,13})
        foreach(int gender in new[]{0,1})
        foreach(float movement in new[]{1f,.6f})
        foreach(string state in new[]{"ground","air","swim"})
        foreach(bool held in new[]{false,true})
        {
            var p=Player(style);var b=R(p,"Entity");
            var member=Blank(F(playerType,"_member").FieldType);var g=Blank(F(member.GetType(),"Gender").FieldType);
            W(g,"ID",gender);W(member,"Gender",g);W(p,"_member",member);
            W(b,"IsGrounded",state=="ground");W(b,"IsWet",state=="swim");W(b,"_friction",1f);
            W(b,"Region",Array.CreateInstance(T("Voxel.VoxelInstance"),3,3,3));
            W(b,"NextTick",Blank(F(bodyType,"NextTick").FieldType));
            W(b,"Pos",Vec(F(bodyType,"Pos").FieldType,0,.5f,0));
            W(b,"Vel",Vec(F(bodyType,"Vel").FieldType,0,state=="air"?-.2f:0,0));
            var input=Blank(T("Input.InputState"));var buttons=new bool[32];buttons[11]=buttons[12]=held;
            W(input,"Input",buttons);W(input,"InputMovement",Vec(F(input.GetType(),"InputMovement").FieldType,movement,0));
            var method=playerType.GetMethod("UpdateInput",All);var matrixType=method.GetParameters()[2].ParameterType.GetElementType();
            method.Invoke(p,new[]{input,(object)0f,New(matrixType)});
            Call(playerType,p,"UpdateJump");W(b,"Force",R(p,"_targetVel"));Call(bodyType,b,"ApplyForce");
            var values=new[]{R(b,"Force"),R(b,"Vel"),R(b,"_isJumping"),R(b,"_jumpFrames")};
            string key=gender+"/"+movement+"/"+state+"/"+held;
            if(style==14)reference[key]=values;
            else Check(values.SequenceEqual(reference[key]),"Actual input/movement differs "+style+"/"+key);
        }
        if(args.Length>3)
        {
            var metrics=new Dictionary<string,object>();
            foreach(int style in new[]{0,1})
            {
                var p=Player(style);var b=R(p,"Entity");W(b,"IsGrounded",true);W(b,"_friction",1f);
                W(b,"NextTick",Blank(F(bodyType,"NextTick").FieldType));
                var input=Blank(T("Input.InputState"));W(input,"Input",new bool[32]);W(input,"InputMovement",Vec(F(input.GetType(),"InputMovement").FieldType,1,0));
                var update=playerType.GetMethod("UpdateInput",All);var matrix=New(update.GetParameters()[2].ParameterType.GetElementType());
                var physics=common.Where(f=>f.FieldType.IsPrimitive||f.FieldType.IsEnum).ToDictionary(f=>f.Name,f=>R(b,f.Name));
                var firstFrames=new List<float>();double distance=0;int frames=0,quarter=0;
                while(distance<1024)
                {
                    update.Invoke(p,new[]{input,(object)0f,matrix});Call(playerType,p,"UpdateJump");W(b,"Force",R(p,"_targetVel"));Call(bodyType,b,"ApplyForce");
                    float dx=Convert.ToSingle(R(R(b,"Vel"),"X"));distance+=dx;frames++;
                    W(b,"Pos",Vec(F(bodyType,"Pos").FieldType,(float)distance,.5f,0));
                    if(frames<=12)firstFrames.Add(dx);if(distance>=256&&quarter==0)quarter=frames;
                    Check(frames<100000,"Flat traversal failed to advance");
                }
                metrics[style==0?"OnFoot":"SharedQuintarGolden14"]=new{NativeStyle=style,Physics=physics,
                    CruiseTilesPerSecond=Convert.ToSingle(R(b,"Speed"))*60,First12FrameDisplacements=firstFrames,
                    FramesAcross256=quarter,SecondsAcross256=quarter/60.0,FramesAcross1024=frames,SecondsAcross1024=frames/60.0,
                    ActualIntegratedDistance=distance,FramesPerSecond=60,GroundFriction=1,
                    Scope="Actual native UpdateInput, UpdateJump and ApplyForce; integrated X on flat ground. No obstacles, slopes, stops or route length inflation."};
            }
            System.IO.File.WriteAllText(args[3],(string)serialize.Invoke(null,new object[]{metrics}));
            Console.WriteLine("EXPORTED native on-foot/shared-Quintar flat60fps physics and1024-tile crossing metrics: "+args[3]);
        }
        string saved=(string)serialize.Invoke(null,new[]{variables});
        var loaded=parse.Invoke(null,new object[]{saved,variables.GetType()});
        foreach(int style in styles)Check((bool)Call(loaded.GetType(),loaded,"GetGlobalFlag","THS_Quintar_Owned_"+style),"Owned style lost in native JSON");
        if(args.Length>2)
        {
            var mod=parse.Invoke(null,new object[]{File.ReadAllText(args[2]),T("SangData.SangMod")});
            IEnumerable<object> Rows(object o,string n)=>((IEnumerable)R(o,n)).Cast<object>();
            IEnumerable<object> Walk(IEnumerable<object> actions)
            {
                foreach(var a in actions)
                {
                    yield return a;var d=R(a,"Data");if(d==null)continue;
                    foreach(string field in new[]{"ConditionActionsTrue","ConditionActionsFalse","Actions"})
                        if(d.GetType().GetField(field,All)!=null)
                            foreach(var child in Walk(Rows(d,field)))yield return child;
                }
            }
            var stables=Rows(mod,"Entities").Where(r=>R(r,"NpcData")!=null&&((string)R(R(r,"NpcData"),"Key")).StartsWith("THS_QuintarStable_",StringComparison.Ordinal)).ToArray();
            Check(stables.Length==9,"Expected headquarters plus eight regional stables");
            int[] expectedLocal={0,0,11,13,0,8,14,12,10};var sales=new List<int>();
            foreach(var row in stables)
            {
                var npc=R(row,"NpcData");string key=(string)R(npc,"Key");int index=int.Parse(key.Substring(key.LastIndexOf('_')+1));
                var actions=Rows(npc,"Pages").SelectMany(p=>Walk(Rows(p,"Actions"))).ToArray();
                var catalogs=actions.Where(a=>Convert.ToInt32(R(a,"ActionType"))==14&&Rows(R(a,"Data"),"Choices").Count()==7).ToArray();
                Check(catalogs.Length==1,"Missing/duplicated local catalog "+key);
                var choices=Rows(R(catalogs[0],"Data"),"Choices").ToArray();
                foreach(int style in styles)Call(variables.GetType(),variables,"SetGlobalFlag","THS_Quintar_Owned_"+style,false);
                bool Visible(object c)=>(bool)Call(T("Field.ConditionEvaluator"),null,"EvaluateCondition",R(c,"Condition"),null);
                var visible=choices.Where(Visible).Select(c=>Convert.ToInt32(R(c,"AnswerVariableValue"))).Where(a=>a!=0).ToArray();
                int[] offerStyles={8,10,11,13,12,14};
                Check(visible.Length==(expectedLocal[index]==0?0:1),"Wrong regional catalog size "+key);
                if(visible.Length==1){int style=offerStyles[visible[0]-10];Check(style==expectedLocal[index],"Wrong regional sale "+key);sales.Add(style);}
                var costs=actions.Where(a=>Convert.ToInt32(R(a,"ActionType"))==14).SelectMany(a=>Rows(R(a,"Data"),"Choices")).Select(c=>Convert.ToInt32(R(c,"Cost"))).Where(n=>n>0).ToArray();
                Check(costs.Length==visible.Length&&costs.All(n=>n==100),"Unequal cost or hidden global purchase "+key);
                foreach(int style in styles)Call(variables.GetType(),variables,"SetGlobalFlag","THS_Quintar_Owned_"+style,true);
                Check(choices.All(Visible),"Owned appearance unavailable at "+key);
            }
            Check(sales.OrderBy(x=>x).SequenceEqual(new[]{8,10,11,12,13,14}),"Styles do not have six unique regional sellers");
            Console.WriteLine("PASS production native JSON catalogs:9 stables;6 unique regional sellers;100gold each;all owned appearances visible everywhere before any seal/sky flag");
        }
        foreach(int style in new[]{0,2,3,4,5,6,7,9})SamePhysics(Player(style),style);
        W(party,"Mods",null);foreach(int style in styles)SamePhysics(Player(style),style);
        S("SangServices","Party",null);foreach(int style in styles)
            Check(Convert.ToInt32(Call(playerType,null,"HSQuintarPhysicsIndex",style))==style,"Null-party fallback changed");
        for(int i=0;i<presets.Length;i++)
        {
            var fs=presets.GetValue(i).GetType().GetFields(All);
            foreach(var f in fs)Check(Equals(f.GetValue(presets.GetValue(i)),snapshots[i][f.Name]),"Global PHYS changed "+i+"/"+f.Name);
        }
        Console.WriteLine("PASS native 7 Quintar styles: Golden14 physical fields; 168 actual input/jump/force cases across 2 genders, digital/analog movement, ground/air/swim, held/released jump; ground/glide sprites; ownership JSON; owl3/Ibex4/salmon9/other mounts and stock/null-party fallback; PHYS unchanged; no game/save writes");
    }
}
