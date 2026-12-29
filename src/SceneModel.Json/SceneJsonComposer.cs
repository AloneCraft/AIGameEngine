using System;
using System.Collections.Generic;
using System.Linq;
namespace AIGameEngine.SceneAnalysis.Json;
/// <summary>
/// ほかの場面から部品として使える場面の一覧。名前は <c>namespace.className</c>。同じ名前のファイルが複数あるときは、
/// 生成器と同じく、パス順で最初の物を使う（SCENE207 が残りを報告する）。
/// </summary>
internal sealed class SceneJsonLibrary {
    private readonly Dictionary<string,SceneJsonValue>Documents=new(StringComparer.Ordinal);
    internal static SceneJsonLibrary Empty { get; }=new();
    /// <param name="Files">場面のファイルのパスと中身。JSON として読めないファイルは、そのファイル自身の誤りとして報告されるので、ここでは除く。</param>
    internal static SceneJsonLibrary Build(IEnumerable<KeyValuePair<string,string>>Files)=>Build(Files,static File=>SceneJsonReader.Parse(File.Value));
    internal static SceneJsonLibrary Build(IEnumerable<KeyValuePair<string,string>>Files,Func<KeyValuePair<string,string>,SceneJsonValue>Read){
        var Library=new SceneJsonLibrary();
        foreach(var File in Files.OrderBy(static File=>File.Key,StringComparer.Ordinal)){
            SceneJsonValue Document;
            try {
                Document=Read(File);
            } catch(SceneJsonException){
                continue;
            }
            if(NameOf(Document) is { }Name&&!Library.Documents.ContainsKey(Name)){ Library.Documents.Add(Name,Document); }
        }
        return Library;
    }
    internal static string?NameOf(SceneJsonValue Document){
        if(Document.Get("className") is not { Kind:SceneJsonKind.String,Text.Length:>0 }ClassName){ return null; }
        return Document.Get("namespace") is { Kind:SceneJsonKind.String,Text.Length:>0 }Namespace?Namespace.Text+"."+ClassName.Text:ClassName.Text;
    }
    internal SceneJsonValue?Find(string Name)=>this.Documents.TryGetValue(Name,out var Document)?Document:null;
}
/// <summary>
/// 場面の中に置いた場面を、1 つの木に展開する。場面とプレハブは同じ物で、区別しない。
/// <list type="bullet"><item><c>"scene":"名前空間.場面"</c> を書いた物は、その場面の一番上の物になる。場面の一番上に書けば、その場面を受け継ぐ。</item>
/// <item>置いた側の <c>name</c>、<c>components</c>、<c>children</c> は重ねる。同じ部品は、書いた値だけを変える。<c>removeComponents</c> は部品を外す。</item>
/// <item><c>overrides</c> は中の物を変える。<c>node</c> は中の場面での id。さらに中の場面の物は <c>置いた物の id/中の id</c>。<c>removed</c> は子ごと外す。</item></list>
/// 展開した物の id は <c>置いた物の id/中の id</c> なので、同じ場面をいくつ置いても重ならない。中の場面から来た値の位置は、置いた場所にそろえる。
/// 診断が、読んでいるファイルの外を指さないようにするためである。
/// </summary>
internal static class SceneJsonComposer {
    internal static readonly string[]InstanceKeys=["scene","overrides","removeComponents"];
    private static readonly string[]OverrideKeys=["node","name","components","removeComponents","children","removed"];
    /// <summary>ほかの場面を使っていなければ、<paramref name="Document"/> をそのまま返す。</summary>
    /// <param name="Report">誤りの先頭、末尾、説明。位置は <paramref name="Document"/> の中を指す。</param>
    internal static SceneJsonValue Compose(SceneJsonValue Document,SceneJsonLibrary Library,Action<int,int,string>Report){
        if(Document.Kind!=SceneJsonKind.Object||Document.Get("root") is not { }Root){ return Document; }
        var Active=new HashSet<string>(StringComparer.Ordinal);
        if(SceneJsonLibrary.NameOf(Document) is { }Name){ Active.Add(Name); }
        var Composed=new Composition(Library,Active).Node(Root,Report);
        return ReferenceEquals(Composed,Root)?Document:With(Document,"root",Composed);
    }
    /// <summary>展開した場面の JSON。画面の下見のように、文字で受け取る側が使う。</summary>
    internal static string ComposeText(string Text,SceneJsonLibrary Library,Action<int,int,string>Report){
        return ComposeText(Text,SceneJsonReader.Parse(Text),Library,Report);
    }
    internal static string ComposeText(string Text,SceneJsonValue Document,SceneJsonLibrary Library,Action<int,int,string>Report){
        var Composed=Compose(Document,Library,Report);
        return ReferenceEquals(Composed,Document)?Text:SceneJsonWriter.Write(ToOut(Composed));
    }
    private sealed class Composition(SceneJsonLibrary Library,HashSet<string>Active) {
        /// <summary>展開した場面の一番上の物。同じ場面を何度置いても、展開は 1 回で済ませる。</summary>
        private readonly Dictionary<string,(SceneJsonValue?Root,string?Problem)>Done=new(StringComparer.Ordinal);
        internal SceneJsonValue Node(SceneJsonValue Node,Action<int,int,string>Report){
            if(Node.Kind!=SceneJsonKind.Object){ return Node; }
            var Children=this.Children(Node.Get("children"),Report);
            if(Node.Get("scene") is not { }Scene){
                foreach(var Property in Node.Properties){
                    if(Property.Name is "overrides" or "removeComponents"){ Report(Property.NameStart,Property.Value.End,$"'{Property.Name}' needs a 'scene' on the same node."); }
                }
                return ReferenceEquals(Children,Node.Get("children"))?Without(Node,InstanceKeys):Without(With(Node,"children",Children!),InstanceKeys);
            }
            if(Scene.Kind!=SceneJsonKind.String||string.IsNullOrWhiteSpace(Scene.Text)){
                Report(Scene.Start,Scene.End,"'scene' must be the full name (namespace.className) of a scene.");
                return Without(Node,InstanceKeys);
            }
            var (Base,Problem)=this.Scene(Scene.Text!);
            if(Base is null){
                Report(Scene.Start,Scene.End,Problem!);
                return Without(Node,InstanceKeys);
            }
            if(Node.Get("overrides") is { }Overrides){
                if(Overrides.Kind!=SceneJsonKind.Array){
                    Report(Overrides.Start,Overrides.End,"'overrides' must be an array.");
                } else {
                    foreach(var Change in Overrides.Items){ Base=this.Override(Base,Change,Scene.Text!,Report); }
                }
            }
            var Id=Node.Get("id") is { Kind:SceneJsonKind.String }IdValue?IdValue.Text:null;
            var Placed=Relocate(Base,Scene.Start,Scene.End,Id,IsRoot:true);
            return Merge(Placed,Node,Children,Scene.Text!,Report);
        }
        private SceneJsonValue?Children(SceneJsonValue?List,Action<int,int,string>Report){
            if(List is not { Kind:SceneJsonKind.Array }){ return List; }
            var Items=new List<SceneJsonValue>(List.Items.Count);
            var Changed=false;
            foreach(var Item in List.Items){
                var Composed=this.Node(Item,Report);
                Changed|=!ReferenceEquals(Composed,Item);
                Items.Add(Composed);
            }
            return Changed?SceneJsonValue.CreateArray(List.Start,List.End,Items):List;
        }
        private (SceneJsonValue?Root,string?Problem)Scene(string Name){
            if(Active.Contains(Name)){ return (null,$"'{Name}' contains itself; a scene cannot be placed inside itself."); }
            if(this.Done.TryGetValue(Name,out var Known)){ return Known; }
            string?Problem=null;
            SceneJsonValue?Root=null;
            if(Library.Find(Name) is not { }Document){
                Problem=$"No scene named '{Name}' (namespace.className) exists in this project.";
            } else if(Document.Get("root") is not { Kind:SceneJsonKind.Object }Inner){
                Problem=$"The scene '{Name}' has no root node.";
            } else {
                Active.Add(Name);
                Root=this.Node(Inner,(_,_,Message)=>Problem??=$"The scene '{Name}' cannot be placed: {Message}");
                Active.Remove(Name);
                if(Problem is not null){ Root=null; }
            }
            return this.Done[Name]=(Root,Problem);
        }
        private SceneJsonValue Override(SceneJsonValue Base,SceneJsonValue Change,string Scene,Action<int,int,string>Report){
            if(Change.Kind!=SceneJsonKind.Object||Change.Get("node") is not { Kind:SceneJsonKind.String }Target){
                Report(Change.Start,Change.End,"An override must be an object with the 'node' id it changes.");
                return Base;
            }
            foreach(var Property in Change.Properties){
                if(Array.IndexOf(OverrideKeys,Property.Name)<0){
                    Report(Property.NameStart,Property.NameStart+Property.Name.Length+2,$"'{Property.Name}' is not an override key (expected {string.Join(", ",OverrideKeys)}).");
                    return Base;
                }
            }
            var Children=this.Children(Change.Get("children"),Report);
            var Found=false;
            SceneJsonValue?Walk(SceneJsonValue Node){
                if(Node.Get("id") is { Kind:SceneJsonKind.String }Id&&Id.Text==Target.Text){
                    Found=true;
                    return Change.Get("removed") is { Kind:SceneJsonKind.True }?null:Merge(Node,Change,Children,Scene,Report,KeepId:true);
                }
                return WalkChildren(Node);
            }
            SceneJsonValue WalkChildren(SceneJsonValue Node){
                if(Node.Get("children") is not { Kind:SceneJsonKind.Array }List){ return Node; }
                for(var Index=0;Index<List.Items.Count;Index++){
                    var Changed=Walk(List.Items[Index]);
                    if(!Found){ continue; }
                    var Items=List.Items.ToList();
                    if(Changed is null){ Items.RemoveAt(Index); }else{ Items[Index]=Changed; }
                    return With(Node,"children",SceneJsonValue.CreateArray(List.Start,List.End,Items));
                }
                return Node;
            }
            var Result=WalkChildren(Base);
            if(!Found){ Report(Target.Start,Target.End,$"The scene '{Scene}' has no node '{Target.Text}' below its root."); }
            return Result;
        }
    }
    /// <summary>置いた側（または変更）に書いた物を、中の場面の物に重ねる。</summary>
    private static SceneJsonValue Merge(SceneJsonValue Base,SceneJsonValue Over,SceneJsonValue?Children,string Scene,Action<int,int,string>Report,bool KeepId=false){
        var Components=Base.Get("components") is { Kind:SceneJsonKind.Array }Known?Known.Items.ToList():[];
        if(Over.Get("removeComponents") is { }Removals){
            foreach(var Removal in Removals.Kind==SceneJsonKind.Array?Removals.Items:[Removals]){
                var At=Removal.Kind==SceneJsonKind.String?Components.FindIndex(Item=>TypeOf(Item)==Removal.Text):-1;
                if(At<0){
                    Report(Removal.Start,Removal.End,$"The node from '{Scene}' has no component '{Removal.Text}' to remove.");
                } else {
                    Components.RemoveAt(At);
                }
            }
        }
        // 配列でない components と、形の誤った部品はそのまま渡し、場面の解析に報告させる。
        var OverComponents=Over.Get("components");
        if(OverComponents is { Kind:SceneJsonKind.Array }){
            var Seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var Item in OverComponents.Items){
                var At=TypeOf(Item) is { }Type&&Seen.Add(Type)?Components.FindIndex(Known=>TypeOf(Known)==Type):-1;
                if(At<0){ Components.Add(Item); }else{ Components[At]=MergeComponent(Components[At],Item); }
            }
        }
        var Items=Base.Get("children") is { Kind:SceneJsonKind.Array }Inner?Inner.Items.ToList():[];
        if(Children is { Kind:SceneJsonKind.Array }){ Items.AddRange(Children.Items); }
        var Properties=new List<SceneJsonProperty>();
        if((KeepId?Base:Over).Get("id") is { }Id){ Properties.Add(new SceneJsonProperty("id",Id.Start,Id)); }
        if((Over.Get("name")??Base.Get("name")) is { }Name){ Properties.Add(new SceneJsonProperty("name",Name.Start,Name)); }
        Properties.Add(new SceneJsonProperty("components",Over.Start,OverComponents is { Kind:not SceneJsonKind.Array }?OverComponents:SceneJsonValue.CreateArray(Over.Start,Over.End,Components)));
        Properties.Add(new SceneJsonProperty("children",Over.Start,Children is { Kind:not SceneJsonKind.Array }?Children:SceneJsonValue.CreateArray(Over.Start,Over.End,Items)));
        // 知らないキーも、場面の解析に報告させる。
        foreach(var Property in Over.Properties){
            if(Property.Name is not ("id" or "name" or "components" or "children")&&Array.IndexOf(InstanceKeys,Property.Name)<0&&Array.IndexOf(OverrideKeys,Property.Name)<0){ Properties.Add(Property); }
        }
        return SceneJsonValue.CreateObject(Over.Start,Over.End,Properties);
    }
    private static SceneJsonValue MergeComponent(SceneJsonValue Base,SceneJsonValue Over){
        if(Over.Get("members") is not { Kind:SceneJsonKind.Object }Members||Base.Get("members") is not { Kind:SceneJsonKind.Object }Known){
            return Over.Get("members") is null?Base:Over;
        }
        var Properties=new List<SceneJsonProperty>();
        foreach(var Property in Known.Properties){
            Properties.Add(Members.Properties.FirstOrDefault(Item=>Item.Name==Property.Name)??Property);
        }
        foreach(var Property in Members.Properties){
            if(Known.Get(Property.Name) is null){ Properties.Add(Property); }
        }
        return With(Over,"members",SceneJsonValue.CreateObject(Members.Start,Members.End,Properties));
    }
    private static string?TypeOf(SceneJsonValue Component)=>Component.Kind==SceneJsonKind.Object&&Component.Get("type") is { Kind:SceneJsonKind.String }Type?Type.Text:null;
    /// <summary>中の場面の物を写し、値の位置を置いた場所に、id を置いた物の下の名前にそろえる。</summary>
    private static SceneJsonValue Relocate(SceneJsonValue Node,int Start,int End,string?Prefix,bool IsRoot){
        var Properties=new List<SceneJsonProperty>(Node.Properties.Count);
        foreach(var Property in Node.Properties){
            var Value=Property.Value;
            if(Property.Name=="id"&&Value.Kind==SceneJsonKind.String&&!IsRoot&&!string.IsNullOrEmpty(Prefix)){
                Value=SceneJsonValue.CreateScalar(SceneJsonKind.String,Start,End,Prefix+"/"+Value.Text);
            } else if(Property.Name=="children"&&Value.Kind==SceneJsonKind.Array){
                Value=SceneJsonValue.CreateArray(Start,End,[..Value.Items.Select(Item=>Item.Kind==SceneJsonKind.Object?Relocate(Item,Start,End,Prefix,IsRoot:false):MoveTo(Item,Start,End))]);
            } else {
                Value=MoveTo(Value,Start,End);
            }
            Properties.Add(new SceneJsonProperty(Property.Name,Start,Value));
        }
        return SceneJsonValue.CreateObject(Start,End,Properties);
    }
    private static SceneJsonValue MoveTo(SceneJsonValue Value,int Start,int End)=>Value.Kind switch{
        SceneJsonKind.Object=>SceneJsonValue.CreateObject(Start,End,[..Value.Properties.Select(Property=>new SceneJsonProperty(Property.Name,Start,MoveTo(Property.Value,Start,End)))]),
        SceneJsonKind.Array=>SceneJsonValue.CreateArray(Start,End,[..Value.Items.Select(Item=>MoveTo(Item,Start,End))]),
        _=>SceneJsonValue.CreateScalar(Value.Kind,Start,End,Value.Text)
    };
    private static SceneJsonValue With(SceneJsonValue Object,string Name,SceneJsonValue Value)=>
        SceneJsonValue.CreateObject(Object.Start,Object.End,[..Object.Properties.Select(Property=>Property.Name==Name?new SceneJsonProperty(Name,Property.NameStart,Value):Property)]);
    private static SceneJsonValue Without(SceneJsonValue Object,string[]Names)=>
        Object.Properties.Any(Property=>Array.IndexOf(Names,Property.Name)>=0)
            ?SceneJsonValue.CreateObject(Object.Start,Object.End,[..Object.Properties.Where(Property=>Array.IndexOf(Names,Property.Name)<0)])
            :Object;
    private static SceneJsonOut ToOut(SceneJsonValue Value){
        switch(Value.Kind){
            case SceneJsonKind.Object:{
                var Result=SceneJsonOut.Object(Multiline:true);
                foreach(var Property in Value.Properties){ Result.Add(Property.Name,ToOut(Property.Value)); }
                return Result;
            }
            case SceneJsonKind.Array:{
                var Result=SceneJsonOut.Array(Multiline:true);
                foreach(var Item in Value.Items){ Result.Add(ToOut(Item)); }
                return Result;
            }
            case SceneJsonKind.String:return SceneJsonOut.String(Value.Text!);
            case SceneJsonKind.Number:return SceneJsonOut.Number(Value.Text!);
            case SceneJsonKind.True:return SceneJsonOut.Boolean(true);
            case SceneJsonKind.False:return SceneJsonOut.Boolean(false);
            default:return SceneJsonOut.Null();
        }
    }
}
