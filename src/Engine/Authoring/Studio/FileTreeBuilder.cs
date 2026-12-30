namespace AIGameEngine.Studio;

internal enum FileTreeRowKind{
    Folder,
    File,
}

/// <summary>Studio 左端「ファイル」ツリーの 1 行。</summary>
internal sealed record FileTreeRow(FileTreeRowKind Kind,string Path,string Name,int Depth,int FileCount,bool Expanded){
    internal bool IsFolder=>this.Kind==FileTreeRowKind.Folder;
    internal bool IsFile=>this.Kind==FileTreeRowKind.File;
}

/// <summary>
/// 相対ファイルパス一覧から、折りたたみ可能なフォルダツリー行を組み立てる純粋ヘルパー。
/// 検索語があるときは一致ファイルを含む祖先フォルダを自動展開する。
/// </summary>
internal static class FileTreeBuilder{
    private sealed class Node(string Path,string Name){
        internal string Path{get;}=Path;
        internal string Name{get;}=Name;
        internal SortedDictionary<string,Node> Folders{get;}=new(StringComparer.OrdinalIgnoreCase);
        internal List<string> Files{get;}=[];
        internal int TotalFiles;
    }

    /// <summary>初期状態で展開するフォルダかどうか（Maps / 場面 / Scenes 直下のみ展開し、Blueprints / 部品 / UE / Gameplay 等は折りたたむ）。</summary>
    internal static bool ShouldExpandByDefault(string FolderPath){
        var Normalized=FolderPath.Replace('\\','/').Trim('/');
        return Normalized is "Scenes" or "Scenes/Maps" or "Scenes/場面";
    }

    internal static HashSet<string> InitialCollapsed(IEnumerable<string> Files){
        var Collapsed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var Raw in Files){
            var PathName=Raw.Replace('\\','/').Trim('/');
            var Slash=PathName.LastIndexOf('/');
            while(Slash>0){
                var Folder=PathName[..Slash];
                if(!ShouldExpandByDefault(Folder)){Collapsed.Add(Folder);}
                Slash=Folder.LastIndexOf('/');
            }
        }
        return Collapsed;
    }

    internal static FileTreeRow[] Build(IEnumerable<string> Files,string? Query,IReadOnlySet<string> CollapsedFolders){
        var TrimQuery=Query?.Trim()??"";
        var Filtering=TrimQuery.Length>0;
        var Root=new Node("","");
        foreach(var Raw in Files){
            if(string.IsNullOrWhiteSpace(Raw)){continue;}
            var Normalized=Raw.Replace('\\','/');
            if(Filtering&&!Normalized.Contains(TrimQuery,StringComparison.OrdinalIgnoreCase)){continue;}
            var Parts=Normalized.Split('/',StringSplitOptions.RemoveEmptyEntries);
            if(Parts.Length==0){continue;}
            var Current=Root;
            var Prefix="";
            for(var I=0;I<Parts.Length-1;I++){
                var Segment=Parts[I];
                Prefix=Prefix.Length==0?Segment:Prefix+"/"+Segment;
                if(!Current.Folders.TryGetValue(Segment,out var Child)){
                    Child=new Node(Prefix,Segment);
                    Current.Folders.Add(Segment,Child);
                }
                Child.TotalFiles++;
                Current=Child;
            }
            Current.Files.Add(Normalized);
        }

        var Rows=new List<FileTreeRow>();
        void Emit(Node Folder,int Depth){
            foreach(var Child in Folder.Folders.Values){
                var Expanded=Filtering||!CollapsedFolders.Contains(Child.Path);
                Rows.Add(new(FileTreeRowKind.Folder,Child.Path,Child.Name,Depth,Child.TotalFiles,Expanded));
                if(Expanded){Emit(Child,Depth+1);}
            }
            Folder.Files.Sort(StringComparer.OrdinalIgnoreCase);
            foreach(var FilePath in Folder.Files){
                var Slash=FilePath.LastIndexOf('/');
                var FileName=Slash>=0?FilePath[(Slash+1)..]:FilePath;
                Rows.Add(new(FileTreeRowKind.File,FilePath,FileName,Depth,0,false));
            }
        }
        Emit(Root,0);
        return Rows.ToArray();
    }
}
