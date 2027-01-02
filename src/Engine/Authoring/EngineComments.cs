using System.Xml;
using System.Xml.Linq;

namespace AIGameEngine.Authoring;

/// <summary>
/// エンジンの型の説明コメント（エンジンの DLL の横の XML）から、表示名と説明の訳を引く。
/// ゲームのビルドは組み立て済みのエンジンを参照するので、型の一覧にはエンジンの説明コメントが入らない。
/// </summary>
internal static class EngineComments{
    private static readonly Lazy<IReadOnlyDictionary<string,XElement>> Members=new(Load);

    /// <summary>型の表示名。言語のコードから名前を引く。なければ null。</summary>
    public static IReadOnlyDictionary<string,string>? TypeNames(string FullName){
        if(!Members.Value.TryGetValue("T:"+FullName,out var Type)){return null;}
        var Tags=Type.Elements("name").ToArray();
        var Short=FullName[(FullName.LastIndexOf('.')+1)..];
        return Names(Tags.FirstOrDefault(Tag=>(string?)Tag.Attribute("of")==Short)??Tags.FirstOrDefault(static Tag=>Tag.Attribute("of")==null));
    }

    /// <summary>値の表示名。値のコメントになければ、型のコメントの <c>of</c> を読む。</summary>
    public static IReadOnlyDictionary<string,string>? MemberNames(string FullName,string Member){
        if(Find(FullName,Member) is {} Own){
            var Tags=Own.Elements("name").ToArray();
            var Tag=Tags.FirstOrDefault(Tag=>(string?)Tag.Attribute("of")==Member)??Tags.FirstOrDefault(static Tag=>Tag.Attribute("of")==null);
            if(Tag!=null){return Names(Tag);}
        }
        if(!Members.Value.TryGetValue("T:"+FullName,out var Type)){return null;}
        return Names(Type.Elements("name").FirstOrDefault(Tag=>string.Equals((string?)Tag.Attribute("of"),Member,StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>値の説明の訳。言語を指定していない説明は日本語。なければ null。</summary>
    public static IReadOnlyDictionary<string,string>? MemberSummaries(string FullName,string Member){
        if(Find(FullName,Member) is not {} Own){return null;}
        var Texts=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var Summary in Own.Elements("summary")){
            Texts[(string?)Summary.Attribute(XNamespace.Xml+"lang")??"ja"]=Plain(Summary);
        }
        return Texts.Count==0?null:Texts;
    }

    private static XElement? Find(string FullName,string Member)=>
        Members.Value.GetValueOrDefault("F:"+FullName+"."+Member)??Members.Value.GetValueOrDefault("P:"+FullName+"."+Member);

    private static IReadOnlyDictionary<string,string>? Names(XElement? Tag)=>
        Tag?.Attributes().Where(static Attribute=>Attribute.Name.LocalName!="of")
            .ToDictionary(static Attribute=>Attribute.Name.LocalName,static Attribute=>Attribute.Value,StringComparer.Ordinal);

    private static string Plain(XElement Summary){
        var Text=new System.Text.StringBuilder();
        foreach(var Node in Summary.DescendantNodes()){
            if(Node is XText Words){
                Text.Append(Words.Value);
            }else if(Node is XElement Element&&((string?)Element.Attribute("cref")??(string?)Element.Attribute("name")) is {} Target){
                // <see cref="T:Name.Space.Type"/> は、最後の名前だけを残す。
                Text.Append(Target[(Target.LastIndexOfAny(['.',':'])+1)..]);
            }
        }
        return string.Concat(Text.ToString().Split('\n').Select(static Line=>Line.Trim()));
    }

    private static IReadOnlyDictionary<string,XElement> Load(){
        var Found=new Dictionary<string,XElement>(StringComparer.Ordinal);
        var FileName=Path.Combine(AppContext.BaseDirectory,typeof(EngineComments).Assembly.GetName().Name+".xml");
        if(!File.Exists(FileName)){return Found;}
        try{
            foreach(var Member in XDocument.Load(FileName).Descendants("member")){
                if((string?)Member.Attribute("name") is {} Name){Found[Name]=Member;}
            }
        }catch(Exception Error)when(Error is IOException or XmlException or UnauthorizedAccessException){
            // 読めないときは、API の名前で出す。
            Found.Clear();
        }
        return Found;
    }
}
