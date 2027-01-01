using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    /// <summary>効果の編集データ、音、ゲームが実行する C# を保存する。C# を手で直してあれば、何も書かずに断る。</summary>
    public static DccSavedAssetResult SaveVfxAsset(string GameDirectory,DccVfxRecipe Recipe,ReadOnlySpan<float> AudioPcm,int SampleRate){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_vfx");
        var RelJson=$"Assets/Effects/{Stem}.vfx.json";
        var RelWav=$"Assets/Effects/{Stem}.wav";
        var RelCs=DccVfxSource.FileName(Stem);
        DccGeneratedSource.RequireNotEdited(GameDirectory,RelCs);
        var Code=DccVfxSource.Write(Recipe,RelWav);
        RequireTypesFree(GameDirectory,RelCs,Code);

        if(Recipe.Kind==DccVfxKind.Destruction){EnablePlugin(GameDirectory,"Destruction");}
        DccGeneratedSource.Write(GameDirectory,RelCs,Code);
        var FullJson=WriteRecipe(GameDirectory,RelJson,Recipe.ToJson());
        DccVideoFileWriter.WriteWavMono16(Path.Combine(GameDirectory,RelWav),AudioPcm,SampleRate);
        return new DccSavedAssetResult(RelJson,FullJson,[RelWav,RelCs]);
    }

    /// <summary>天候の編集データを保存する。雨を降らせるときは、雨の C# も書き出す。</summary>
    public static DccSavedAssetResult SaveLookdevAsset(string GameDirectory,DccLookdevSettings Settings){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Settings);
        var RelJson=$"Assets/Lookdev/{SanitizeFileStem(Settings.Name,"dcc_lookdev")}.lookdev.json";
        string[] Sources=[];
        if(Settings.RainIntensity>=DccLookdevScene.LeastRain){
            WriteShared(GameDirectory,DccLookdevRain.FileName,DccLookdevRain.Code);
            Sources=[DccLookdevRain.FileName];
        }
        return new DccSavedAssetResult(RelJson,WriteRecipe(GameDirectory,RelJson,Settings.ToJson()),Sources);
    }

    /// <summary>手触りの編集データ、音、ゲームが使う C# を保存する。設定の C# を手で直してあれば、何も書かずに断る。</summary>
    public static DccSavedAssetResult SaveGameFeelAsset(string GameDirectory,DccGameFeelRecipe Recipe,ReadOnlySpan<float> HitPcm,int SampleRate){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_feel");
        var RelJson=$"Assets/Feel/{Stem}.gamefeel.json";
        var RelWav=$"Assets/Feel/{Stem}.wav";
        var RelCs=DccGameFeelSource.FileName(Stem);
        DccGeneratedSource.RequireNotEdited(GameDirectory,RelCs);
        var Code=DccGameFeelSource.Write(Recipe,RelWav);
        RequireTypesFree(GameDirectory,RelCs,Code);
        WriteShared(GameDirectory,DccGameFeelSource.SharedFile,DccGameFeelSource.SharedCode);
        DccGeneratedSource.Write(GameDirectory,RelCs,Code);
        var FullJson=WriteRecipe(GameDirectory,RelJson,Recipe.ToJson());
        DccVideoFileWriter.WriteWavMono16(Path.Combine(GameDirectory,RelWav),HitPcm,SampleRate);
        return new DccSavedAssetResult(RelJson,FullJson,[RelWav,RelCs,DccGameFeelSource.SharedFile]);
    }

    /// <summary>どの設定からも使う C# を書く。人が手で直したファイルは、そのまま使う。</summary>
    private static void WriteShared(string GameDirectory,string RelativePath,string Code){
        try{DccGeneratedSource.RequireNotEdited(GameDirectory,RelativePath);}
        catch(InvalidOperationException){return;}
        DccGeneratedSource.Write(GameDirectory,RelativePath,Code);
    }

    private static string WriteRecipe(string GameDirectory,string RelativePath,string Json){
        var Full=Path.Combine(GameDirectory,RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Json+"\n",new UTF8Encoding(false));
        return Full;
    }

    /// <summary>行の先頭から書いた、外側の型。中に入れた型は、ほかと重なってもよい。</summary>
    private static readonly Regex DeclaredType=new(@"^(?:\w+\s+)*(?:struct|class|record|interface|enum)\s+(\w+)",RegexOptions.CultureInvariant|RegexOptions.Multiline);

    /// <summary>
    /// 書き出す型が、ゲームのほかの C# にもあるときは断る。両方あるとゲームをビルドできない。
    /// 「a_b」と「a b」のように、名前が違っても同じ型になることがある。
    /// </summary>
    private static void RequireTypesFree(string GameDirectory,string RelativePath,string Code){
        var Own=Path.GetFullPath(Path.Combine(GameDirectory,RelativePath));
        var Folder=Path.Combine(GameDirectory,"Source");
        if(!Directory.Exists(Folder)){return;}
        var Types=DeclaredType.Matches(Code).Select(static Match=>Match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        foreach(var Other in Directory.EnumerateFiles(Folder,"*.cs",SearchOption.AllDirectories)){
            if(string.Equals(Path.GetFullPath(Other),Own,StringComparison.OrdinalIgnoreCase)){continue;}
            var Taken=DeclaredType.Matches(File.ReadAllText(Other)).Select(static Match=>Match.Groups[1].Value).FirstOrDefault(Types.Contains);
            if(Taken==null){continue;}
            throw new InvalidOperationException($"「{Path.GetFileName(Other)}」が同じ型 {Taken} を使っています。別の名前で保存してください。");
        }
    }

    /// <summary>ゲームのプロジェクトで、エンジンの追加部品を使えるようにする。既に使っていれば何もしない。</summary>
    internal static void EnablePlugin(string GameDirectory,string Plugin){
        var Project=Path.Combine(GameDirectory,Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(GameDirectory)))+".csproj");
        if(!File.Exists(Project)){return;}
        XDocument Xml;
        try{Xml=XDocument.Load(Project,LoadOptions.PreserveWhitespace);}
        catch(XmlException Error){throw new InvalidOperationException($"「{Path.GetFileName(Project)}」を読めないため、{Plugin} を使えるようにできません。{Error.Message}",Error);}
        var Named=Xml.Descendants().FirstOrDefault(static Node=>Node.Name.LocalName=="CgePlugins"&&Node.Attribute("Condition")==null&&Node.Parent?.Attribute("Condition")==null);
        if(Named!=null){
            var Names=Named.Value.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            if(Names.Contains(Plugin,StringComparer.Ordinal)){return;}
            Named.Value=string.Join(';',Names.Append(Plugin));
        }else{
            var Group=Xml.Descendants().FirstOrDefault(static Node=>Node.Name.LocalName=="PropertyGroup"&&Node.Attribute("Condition")==null)
                ??throw new InvalidOperationException($"「{Path.GetFileName(Project)}」に設定を足す場所がないため、{Plugin} を使えるようにできません。");
            Group.AddFirst(new XText("\n    "),new XElement(Group.Name.Namespace+"CgePlugins",Plugin));
        }
        using var Writer=XmlWriter.Create(Project,new XmlWriterSettings{OmitXmlDeclaration=Xml.Declaration==null,Encoding=new UTF8Encoding(false),NewLineHandling=NewLineHandling.None});
        Xml.Save(Writer);
    }
}
