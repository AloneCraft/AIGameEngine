using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.EngineHarness;

/// <summary>
/// 壊した実装や、手順を外した依頼を試すための複製。作業ツリーには、人や別の AI の変更があるので触れない。
/// 2 回目からは変わったファイルだけを写し、ビルドの中間結果を使い回す。
/// </summary>
internal sealed class WorkspaceCopy{
    private sealed record Entry(long Length,long Modified);
    private readonly Repository Source;
    private readonly string ManifestPath;
    private readonly Dictionary<string,Entry> Manifest;
    private readonly string[] Hide;
    internal string Root{get;}

    internal WorkspaceCopy(Repository Source,string Name):this(Source,Source.CopyDirectory(Name),[]){}

    /// <param name="Hide">複製に入れないファイルとフォルダー。</param>
    internal WorkspaceCopy(Repository Source,string Folder,string[] Hide){
        this.Source=Source;
        this.Hide=Hide;
        this.Root=Path.Combine(Folder,"repo");
        this.ManifestPath=Path.Combine(Folder,"copied.json");
        this.Manifest=[];
        if(File.Exists(this.ManifestPath)){this.Manifest=FeatureFiles.Read<Dictionary<string,Entry>>(this.ManifestPath);}
    }

    internal async Task Synchronize(CancellationToken Token){
        var Listed=await ProcessRunner.Run(["git","-c","core.quotepath=false","ls-files","-co","--exclude-standard","-z"],this.Source.Root,TimeSpan.FromMinutes(2),Token);
        if(Listed.ExitCode!=0||Listed.TimedOut){throw new HarnessException(T("Git からファイルの一覧を得られません。","Cannot get the file list from Git. ","No se puede obtener de Git la lista de archivos. ","无法从 Git 取得文件列表。","Git에서 파일 목록을 얻을 수 없습니다. ")+Listed.Output);}
        var Current=Listed.Output.Split(['\0','\n'],StringSplitOptions.RemoveEmptyEntries).Distinct()
            .Where(Item=>File.Exists(Path.Combine(this.Source.Root,Item))&&!this.Hide.Any(Hidden=>Repository.Covers(Hidden,Item))).ToHashSet();
        foreach(var Removed in this.Manifest.Keys.Where(Item=>!Current.Contains(Item)).ToArray()){
            File.Delete(Path.Combine(this.Root,Removed));
            this.Manifest.Remove(Removed);
        }
        foreach(var Item in Current){
            Token.ThrowIfCancellationRequested();
            var Info=new FileInfo(Path.Combine(this.Source.Root,Item));
            var Now=new Entry(Info.Length,Info.LastWriteTimeUtc.Ticks);
            if(!this.Manifest.TryGetValue(Item,out var Before)||Before!=Now){
                this.Copy(Item);
                this.Manifest[Item]=Now;
            }
        }
        this.Save();
    }

    /// <summary>1 か所を壊し、<paramref name="Work"/> が終わったら元に戻す。途中で止まった場合は、次の同期で写し直す。</summary>
    internal async Task<T> Break<T>(FeatureMutant Mutant,Func<Task<T>> Work){
        var Relative=Path.GetRelativePath(this.Source.Root,this.Source.Resolve(Mutant.File)).Replace('\\','/');
        var Target=Path.Combine(this.Root,Relative);
        if(!this.Manifest.TryGetValue(Relative,out var Known)||!File.Exists(Target)){throw new HarnessException(Mutant.Id+AIGameEngine.Contracts.UiText.T(" の対象ファイルがありません: "," target file does not exist: ",": no existe el archivo de destino: "," 的目标文件不存在：","의 대상 파일이 없습니다: ")+Relative);}
        var Text=File.ReadAllText(Target);
        var Broken=ReplaceOnce(Text,Mutant.Find,Mutant.Replace,Mutant.Id,Relative);
        this.Manifest.Remove(Relative);
        this.Save();
        File.WriteAllText(Target,Broken);
        try{
            return await Work();
        }finally{
            File.WriteAllText(Target,Text);
            this.Manifest[Relative]=Known;
            this.Save();
        }
    }

    /// <summary>改行の形を対象に合わせ、ちょうど 1 か所に一致したときだけ置き換える。</summary>
    internal static string ReplaceOnce(string Text,string Find,string Replace,string Label,string Relative){
        var NewLine="\n";
        if(Text.Contains("\r\n",StringComparison.Ordinal)){NewLine="\r\n";}
        Find=Find.ReplaceLineEndings(NewLine);
        var First=Text.IndexOf(Find,StringComparison.Ordinal);
        if(First<0||Text.IndexOf(Find,First+1,StringComparison.Ordinal)>=0){
            throw new HarnessException(Label+T(" の find は "," find must match exactly once in ",": find debe coincidir exactamente una vez en "," 的 find 在 ","의 find는 ")+Relative+T(" の中でちょうど 1 か所に一致する必要があります。",".","."," 中须恰好匹配 1 处。"," 안에서 정확히 1곳에 일치해야 합니다."));
        }
        return Text[..First]+Replace.ReplaceLineEndings(NewLine)+Text[(First+Find.Length)..];
    }

    private void Copy(string Item){
        var Target=Path.Combine(this.Root,Item);
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.Copy(Path.Combine(this.Source.Root,Item),Target,true);
        // 元の古い更新時刻のままだと、壊した版のビルド結果が新しいとみなされ、作り直されない。
        File.SetAttributes(Target,FileAttributes.Normal);
        File.SetLastWriteTimeUtc(Target,DateTime.UtcNow);
    }

    private void Save()=>FeatureFiles.Write(this.ManifestPath,this.Manifest);
}
