using System.Text.Json.Nodes;
using AIGameEngine.Authoring;

namespace AIGameEngine.GameHarness;

internal static class 素材{
    // 共有ライブラリの参照名が SDK と異なる場合にだけ、明示的にローカルコピーを作る。
    internal static object 準備(GameWorkspace Workspace,string Template){
        if(!Workspace.Templates.Contains(Template)||Workspace.AssetRoot==null){
            throw new ArgumentException("テンプレート名と --assets で素材ライブラリを指定してください。");
        }
        var Source=new DirectoryInfo(Path.Combine(Workspace.AssetRoot,Template,"Assets"));
        if(!Source.Exists){throw new DirectoryNotFoundException(Source.FullName);}
        var Root=Path.Combine(Workspace.GamesRoot,".assets-"+Guid.NewGuid().ToString("N"));
        if(Root.StartsWith(Path.TrimEndingDirectorySeparator(Source.FullName)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){
            throw new IOException("コピー先の --games は元の素材フォルダーの外を指定してください。");
        }
        var Updated=new List<string>();
        void Copy(DirectoryInfo Folder,string Destination){
            if(Folder.Attributes.HasFlag(FileAttributes.ReparsePoint)){throw new IOException("リンクはコピーできません。 "+Folder.FullName);}
            Directory.CreateDirectory(Destination);
            foreach(var Entry in Folder.EnumerateFileSystemInfos()){
                var Target=Path.Combine(Destination,Entry.Name);
                if(Entry is DirectoryInfo Child){Copy(Child,Target);continue;}
                if(Entry.Attributes.HasFlag(FileAttributes.ReparsePoint)){throw new IOException("リンクはコピーできません。 "+Entry.FullName);}
                if(Entry.Name.EndsWith(".glb.meta",StringComparison.OrdinalIgnoreCase)||Entry.Name.EndsWith(".gltf.meta",StringComparison.OrdinalIgnoreCase)){
                    var Meta=JsonNode.Parse(File.ReadAllText(Entry.FullName))!.AsObject();
                    if((string?)Meta["importer"]=="aige.gltf"){
                        Meta["importer"]="cge.gltf";
                        using var Output=new FileStream(Target,FileMode.CreateNew,FileAccess.Write);
                        System.Text.Json.JsonSerializer.Serialize(Output,Meta);
                        Updated.Add(Path.GetRelativePath(Source.FullName,Entry.FullName));
                        continue;
                    }
                }
                File.Copy(Entry.FullName,Target);
            }
        }
        Copy(Source,Path.Combine(Root,Template,"Assets"));
        return new{Assets=Root,Template,Updated};
    }
}
