using System.Text;
using System.Text.RegularExpressions;
using AIGameEngine.SceneAnalysis;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetDependencyAnalyzer{
    /// <summary>読んだ言葉を素材と結び付け、素材ごとに使い道を決める。</summary>
    private sealed class UseGraph{
        private readonly string Root;
        private readonly string? Template;
        private readonly string[] Paths;
        private readonly HashSet<string> Known;
        private readonly ILookup<string,string> ByName,ByStem;
        private readonly Dictionary<string,List<string>> ByFolder=new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string,List<string>> ByMember=new(StringComparer.Ordinal);
        private readonly Dictionary<string,List<string>> ByMemberFolder=new(StringComparer.Ordinal);
        private readonly Dictionary<string,string> Certain=new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string,string> Doubtful=new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> Editing=new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<(string Source,string Target),DccAssetDependencyEdge> Edges=[];
        private readonly Dictionary<(string Source,string Target),DccBrokenReference> Broken=[];
        private readonly List<string> Unread=[];
        private string? RootTaker,Lister;

        internal UseGraph(string Root,string[] Paths){
            this.Root=Root;
            this.Template=TemplateAssets.SourceDirectory(Root);
            this.Paths=Paths;
            this.Known=new(Paths,StringComparer.OrdinalIgnoreCase);
            this.ByName=Paths.ToLookup(static Item=>Path.GetFileName(Item),StringComparer.OrdinalIgnoreCase);
            this.ByStem=Paths.SelectMany(static Item=>Stems(Item).Select(Stem=>(Stem,Item))).ToLookup(static Pair=>Pair.Stem,static Pair=>Pair.Item,StringComparer.OrdinalIgnoreCase);
            var Catalog=AssetCatalogLayout.Map(Paths);
            foreach(var Item in Paths){
                var Parts=Item.Split('/');
                for(var Count=2;Count<Parts.Length;Count++){
                    Add(this.ByFolder,string.Join('/',Parts.Take(Count)),Item);
                    if(Count>2){Add(this.ByFolder,Parts[Count-1],Item);}
                }
                if(Parts.Length>2){Add(this.ByFolder,Parts[1],Item);}
                this.AddMembers(Item,Parts,Catalog[Item]);
            }
        }

        private static void Add(Dictionary<string,List<string>> Table,string Key,string Item){
            if(!Table.TryGetValue(Key,out var Items)){Table[Key]=Items=[];}
            if(!Items.Contains(Item)){Items.Add(Item);}
        }

        private static string[] Stems(string Item){
            var Name=Path.GetFileName(Item);
            var Last=Path.GetFileNameWithoutExtension(Name);
            var First=Name.Split('.')[0];
            if(First==Last||First.Length==0){return [Last];}
            return [Last,First];
        }

        /// <summary>C# での名前を作る。名前が重なると後ろに文字が付くので、付いた形と付かない形の両方を入れる。</summary>
        private void AddMembers(string Item,string[] Parts,string CatalogName){
            var Folder="Assets";
            var Parent="Assets";
            Add(this.ByMemberFolder,Folder,Item);
            foreach(var Part in Parts.Skip(1).Take(Parts.Length-2)){
                Parent=AssetCatalogLayout.FolderName(Parent,Part);
                Folder+="."+Parent.TrimStart('@');
                Add(this.ByMemberFolder,Folder,Item);
            }
            var Stem=Path.GetFileNameWithoutExtension(Item);
            Add(this.ByMember,Folder+"."+AssetCatalogLayout.Identifier(Stem).TrimStart('@'),Item);
            Add(this.ByMember,Folder+"."+AssetCatalogLayout.Identifier(Stem+"_"+Path.GetExtension(Item).TrimStart('.')).TrimStart('@'),Item);
            Add(this.ByMember,CatalogName.Replace("@","",StringComparison.Ordinal),Item);
        }

        internal void Read(string FullPath){
            var Source=Relative(this.Root,FullPath);
            byte[] Bytes;
            try{
                if(new FileInfo(FullPath).Length>LongestText){
                    this.Unread.Add(Source);
                    return;
                }
                Bytes=File.ReadAllBytes(FullPath);
            }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
                this.Unread.Add(Source);
                return;
            }
            if(Bytes.AsSpan(0,Math.Min(Bytes.Length,4096)).Contains((byte)0)){
                this.ReadWords(Source,DccAssetWords.ReadBinary(Bytes,Source.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)),CanMiss:true);
            }else{
                this.ReadWords(Source,this.WordsOf(Source,Encoding.UTF8.GetString(Bytes)),CanMiss:true);
            }
        }

        /// <summary>編集中の中身は、使っている印だけに使う。参照切れは、保存した物で数える。</summary>
        internal void ReadUnsaved(string Source,string Text)=>this.ReadWords(Source,this.WordsOf(Source,Text),CanMiss:false);

        private DccAssetWords WordsOf(string Source,string Text){
            if(Source.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){return DccAssetWords.ReadCode(Text);}
            if(!this.Known.Contains(Source)||!IsEditingSource(Source,Text)){return DccAssetWords.ReadText(Text);}
            this.Editing.Add(Source);
            return DccAssetWords.ReadEditing(Text);
        }

        private void ReadWords(string Source,DccAssetWords Words,bool CanMiss){
            if(Words.ListsFolders){this.Lister??=Source;}
            if(Words.TakesRoot){this.RootTaker??=Source;}
            foreach(var Word in Words.Words){this.ReadWord(Source,Word.Replace('\\','/'),Words.IsEditing,CanMiss);}
            foreach(var Line in Words.Loose){this.ReadWord(Source,Line.Replace('\\','/'),Words.IsEditing,CanMiss:false);}
            foreach(var Member in Words.Members){this.ReadMember(Source,Member);}
            foreach(Match Found in FileName().Matches(Words.Raw)){
                foreach(var Item in this.ByName[Found.Value]){this.Doubt(Source,Item,T("の中に、ファイルの名前がある","contains a file name","contiene el nombre del archivo","中包含文件名","안에 파일 이름이 있음"));}
            }
        }

        private void ReadWord(string Source,string Word,bool IsEditing,bool CanMiss=true){
            var At=Word.IndexOf("Assets/",StringComparison.OrdinalIgnoreCase);
            if(At>=0){
                while(At>=0){
                    this.ReadPath(Source,Word,At,CanMiss);
                    At=Word.IndexOf("Assets/",At+7,StringComparison.OrdinalIgnoreCase);
                }
                return;
            }
            if(Word.Length==0||Word.Length>1024){return;}
            if(Word.Contains(DccAssetWords.Hole)){
                this.ReadJoinedName(Source,Word);
                return;
            }
            // 隣のファイルを指す書き方
            var Beside=this.Beside(Source,Word);
            if(Beside!=null){
                this.Use(Source,Beside);
                return;
            }
            if(IsEditing){return;}
            var Name=Word.TrimEnd('/');
            foreach(var Item in this.ByName[Path.GetFileName(Name)]){this.Doubt(Source,Item,T("の中に、ファイルの名前がある","contains a file name","contiene el nombre del archivo","中包含文件名","안에 파일 이름이 있음"));}
            foreach(var Item in this.ByStem[Name]){this.Doubt(Source,Item,T("の中に、同じ名前がある","contains the same name","contiene el mismo nombre","中包含相同的名称","안에 같은 이름이 있음"));}
            if(this.ByFolder.TryGetValue(Name,out var Inside)){
                foreach(var Item in Inside){this.Doubt(Source,Item,T("が、このフォルダーの名前を使っている","uses the name of this folder","usa el nombre de esta carpeta","使用了此文件夹的名称","이(가) 이 폴더의 이름을 사용함"));}
            }
        }

        private string? Beside(string Source,string Word){
            if(Word.IndexOfAny(['<','>','|','*','?','"','\n'])>=0){return null;}
            try{
                var Folder=Path.GetDirectoryName(Path.Combine(this.Root,Source))!;
                foreach(var Name in (string[])[Word,Uri.UnescapeDataString(Word)]){
                    var Full=Relative(this.Root,Path.GetFullPath(Path.Combine(Folder,Name)));
                    if(this.Known.Contains(Full)){return Full;}
                }
            }catch(Exception Error)when(Error is ArgumentException or NotSupportedException or PathTooLongException){
                // 場所として読めない言葉は、場所ではない
            }
            return null;
        }

        /// <summary>「Assets/」から始まる所を読む。ちょうど合う素材がなければ、途中まで同じ素材を疑う。</summary>
        private void ReadPath(string Source,string Word,int At,bool CanMiss){
            if(this.IsPluginAsset(Word,At)){return;}
            var Rest=Word[At..];
            var End=Rest.IndexOfAny(['"','<','>','|','\r','\n']);
            if(End>=0){Rest=Rest[..End];}
            for(var Length=Rest.Length;Length>7;Length=Rest.LastIndexOfAny([' ',',',')',';',':',']','}','&','#','?','\''],Length-1)){
                var Found=Rest[..Length].TrimEnd();
                if(this.Known.Contains(Found)){
                    this.Use(Source,Found);
                    return;
                }
            }
            if(WholePath().Match(Rest) is {Success:true} Whole){
                if(CanMiss){this.Miss(Source,Whole.Value);}
                return;
            }
            if(Rest.Contains('*')&&Path.GetExtension(Source) is ".csproj" or ".props" or ".targets"){return;}
            if(Rest.Contains(DccAssetWords.Hole)||Rest.Contains('*')){
                this.Match(Source,Rest,this.Paths,static Item=>Item);
                return;
            }
            if(this.ByFolder.TryGetValue(Rest.TrimEnd('/'),out var Inside)){
                foreach(var Item in Inside){this.Doubt(Source,Item,T("が、このフォルダーを指している","points to this folder","apunta a esta carpeta","指向此文件夹","이(가) 이 폴더를 가리킴"));}
                return;
            }
            foreach(var Item in this.Paths){
                if(Rest.Length>7&&Item.StartsWith(Rest,StringComparison.OrdinalIgnoreCase)){this.Doubt(Source,Item,T("が、この名前の前半を使っている","uses the first half of this name","usa la primera parte de este nombre","使用了此名称的前半部分","이(가) 이 이름의 앞부분을 사용함"));}
            }
        }

        /// <summary>分からない所を含む名前に、当てはまる素材を疑う。</summary>
        private void Match(string Source,string Shape,IEnumerable<string> Items,Func<string,string> Name){
            var Pattern=new StringBuilder("^");
            foreach(var Letter in Shape){
                if(Letter is DccAssetWords.Hole or '*'){Pattern.Append(".*");}
                else{Pattern.Append(Regex.Escape(Letter.ToString()));}
            }
            var Test=new Regex(Pattern.ToString(),RegexOptions.IgnoreCase|RegexOptions.NonBacktracking);
            foreach(var Item in Items){
                if(Test.IsMatch(Name(Item))){this.Doubt(Source,Item,T("が組み立てる名前に当てはまる","builds names that match this","construye nombres que coinciden","组合出的名称与之匹配","이(가) 조합하는 이름에 해당함"));}
            }
        }

        /// <summary>「Assets/」のない、組み立てる名前。フォルダーの続きか、ファイルの名前だけを比べる。</summary>
        private void ReadJoinedName(string Source,string Word){
            var Last=Word.TrimStart('/').Split('/')[^1];
            if(!Last.Contains('.')||Last.EndsWith('.')){return;}
            this.Match(Source,Last,this.Paths,static Item=>Path.GetFileName(Item));
        }

        private bool IsPluginAsset(string Word,int At){
            if(At==0||Word[At-1]!='/'){return false;}
            var Before=Word[..(At-1)].Split('/');
            return Before.Length>=2&&Before[^2].TrimStart('"').Equals("Plugins",StringComparison.OrdinalIgnoreCase);
        }

        private void ReadMember(string Source,string[] Names){
            for(var Count=Names.Length;Count>=2;Count--){
                var Name=string.Join('.',Names.Take(Count));
                if(this.ByMember.TryGetValue(Name,out var Items)){
                    foreach(var Item in Items){this.Use(Source,Item);}
                    return;
                }
                if(this.ByMemberFolder.TryGetValue(Name,out var Inside)){
                    foreach(var Item in Inside){this.Doubt(Source,Item,T("が、このフォルダーの素材の一覧を使っている","uses the asset list of this folder","usa la lista de recursos de esta carpeta","使用了此文件夹的资源列表","이(가) 이 폴더의 에셋 목록을 사용함"));}
                    return;
                }
            }
            if(Names.Length==1){
                foreach(var Item in this.Paths){this.Doubt(Source,Item,T("が、素材の一覧をまとめて使っている","uses the whole asset list","usa la lista completa de recursos","整体使用资源列表","이(가) 에셋 목록을 통째로 사용함"));}
            }
        }

        private static bool IsItself(string Source,string Target)=>Source.Equals(Target,StringComparison.OrdinalIgnoreCase)||Target.Equals(OwnerOf(Source),StringComparison.OrdinalIgnoreCase);

        private void Use(string Source,string Target){
            if(IsItself(Source,Target)){return;}
            this.Edges.TryAdd((Source,Target),new(Source,Target,true));
            this.Certain.TryAdd(Target,Source);
        }

        private void Doubt(string Source,string Target,string Why){
            if(!IsItself(Source,Target)){this.Doubtful.TryAdd(Target,Source+" "+Why);}
        }

        private void Miss(string Source,string Target){
            if(File.Exists(Path.Combine(this.Root,Target))||this.Template!=null&&File.Exists(Path.Combine(this.Template,Target))){return;}
            if(Cooked.Any(Suffix=>Target.EndsWith(Suffix,StringComparison.OrdinalIgnoreCase))){return;}
            if(!this.Edges.TryAdd((Source,Target),new(Source,Target,false))){return;}
            var Same=this.ByName[Path.GetFileName(Target)].ToArray();
            var Problem="";
            if(Same.Length==0){Problem=T("同じ名前の素材が、ほかの場所にもありません。","No asset with the same name exists elsewhere.","No hay ningún recurso con el mismo nombre en otro lugar.","其他位置也没有同名资源。","같은 이름의 에셋이 다른 곳에도 없습니다.");}
            else if(Same.Length>1){Problem=T($"同じ名前の素材が {Same.Length} 個あり、どれか決められません。",$"There are {Same.Length} assets with the same name, so one cannot be chosen.",$"Hay {Same.Length} recursos con el mismo nombre y no se puede decidir cuál es.",$"有 {Same.Length} 个同名资源，无法确定是哪一个。",$"같은 이름의 에셋이 {Same.Length}개 있어 어느 것인지 정할 수 없습니다.");}
            else if(Source.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){Problem=T("C# は自動で書き換えません。自分で直してください。","C# is not rewritten automatically. Fix it yourself.","C# no se reescribe automáticamente. Corrígelo tú.","不会自动改写 C#。请自行修改。","C#은 자동으로 고쳐 쓰지 않습니다. 직접 수정하세요.");}
            this.Broken[(Source,Target)]=new(Source,Target,Same.Length==1?Same[0]:null,Problem);
        }

        internal DccAssetDependencyReport Finish(){
            if(this.RootTaker!=null&&this.Lister!=null){
                foreach(var Item in this.Paths){this.Doubt(this.Lister,Item,T("が、素材のフォルダーの中身を並べて使っているかもしれない","may list and use the contents of the asset folder","puede listar y usar el contenido de la carpeta de recursos","可能在遍历使用资源文件夹的内容","이(가) 에셋 폴더의 내용을 나열해 쓸 수 있음"));}
            }
            var Uses=new Dictionary<string,DccAssetUseEntry>(StringComparer.OrdinalIgnoreCase);
            foreach(var Item in this.Paths){Uses[Item]=this.Judge(Item);}
            foreach(var Item in this.Paths){
                var Owner=OwnerOf(Item);
                if(Owner==null){continue;}
                // 付属のファイルは、元の素材と同じ扱いにする
                if(Uses.TryGetValue(Owner,out var Above)){Uses[Item]=new(Item,Above.Use,T($"{Path.GetFileName(Owner)} の付属",$"Attached to {Path.GetFileName(Owner)}",$"Adjunto de {Path.GetFileName(Owner)}",$"{Path.GetFileName(Owner)} 的附属文件",$"{Path.GetFileName(Owner)}의 부속"));}
                else{Uses[Item]=new(Item,DccAssetUse.Unknown,T("元の素材が見つからない付属のファイル","Attached file whose source asset is missing","Archivo adjunto sin su recurso original","找不到原资源的附属文件","원본 에셋을 찾을 수 없는 부속 파일"));}
            }
            var Assets=this.Paths.Select(Item=>Uses[Item]).ToArray();
            int Count(DccAssetUse Use)=>Assets.Count(Item=>Item.Use==Use);
            var Summary=T($"素材 {Assets.Length} 個：使用中 {Count(DccAssetUse.Used)}、編集用の元データ {Count(DccAssetUse.EditingSource)}、不明 {Count(DccAssetUse.Unknown)}、未使用 {Count(DccAssetUse.Unused)}。参照切れ {this.Broken.Count} 件。",$"{Assets.Length} assets: {Count(DccAssetUse.Used)} used, {Count(DccAssetUse.EditingSource)} editing sources, {Count(DccAssetUse.Unknown)} unknown, {Count(DccAssetUse.Unused)} unused. {this.Broken.Count} broken references.",$"{Assets.Length} recursos: {Count(DccAssetUse.Used)} en uso, {Count(DccAssetUse.EditingSource)} fuentes de edición, {Count(DccAssetUse.Unknown)} desconocidos, {Count(DccAssetUse.Unused)} sin usar. {this.Broken.Count} referencias rotas.",$"资源 {Assets.Length} 个：使用中 {Count(DccAssetUse.Used)}、编辑用原始数据 {Count(DccAssetUse.EditingSource)}、不明 {Count(DccAssetUse.Unknown)}、未使用 {Count(DccAssetUse.Unused)}。引用缺失 {this.Broken.Count} 处。",$"에셋 {Assets.Length}개: 사용 중 {Count(DccAssetUse.Used)}, 편집용 원본 {Count(DccAssetUse.EditingSource)}, 불명 {Count(DccAssetUse.Unknown)}, 미사용 {Count(DccAssetUse.Unused)}. 끊어진 참조 {this.Broken.Count}건.");
            if(this.Unread.Count>0){Summary+=T($"読めないファイルが {this.Unread.Count} 個あるため、未使用とは決めません。",$" {this.Unread.Count} files cannot be read, so nothing is declared unused.",$" Hay {this.Unread.Count} archivos ilegibles, así que no se da nada por no usado.",$"有 {this.Unread.Count} 个文件无法读取，因此不判定为未使用。",$"읽을 수 없는 파일이 {this.Unread.Count}개 있어 미사용으로 판정하지 않습니다.");}
            return new(Assets.Length,this.Edges.Count,[..this.Edges.Values],[..this.Broken.Values],Assets,this.Unread,Summary);
        }

        private DccAssetUseEntry Judge(string Item){
            if(this.Certain.TryGetValue(Item,out var Source)){return new(Item,DccAssetUse.Used,Source+T(" が使っている"," uses it"," lo usa"," 正在使用"," 에서 사용 중"));}
            if(this.Editing.Contains(Item)||IsEditingSource(Item)){return new(Item,DccAssetUse.EditingSource,T("道具で続きを編集するための元データ","Source data for continuing edits in a tool","Datos originales para seguir editando con una herramienta","用于在工具中继续编辑的原始数据","도구에서 이어서 편집하기 위한 원본 데이터"));}
            if(this.Doubtful.TryGetValue(Item,out var Why)){return new(Item,DccAssetUse.Unknown,Why);}
            if(!Judged.Any(Suffix=>Item.EndsWith(Suffix,StringComparison.OrdinalIgnoreCase))){return new(Item,DccAssetUse.Unknown,T("使い道を決められない形式","A format whose use cannot be determined","Un formato cuyo uso no se puede determinar","无法判断用途的格式","용도를 정할 수 없는 형식"));}
            var Folder=Item[..Item.LastIndexOf('/')];
            var Partner=this.ByStem[Path.GetFileName(Item).Split('.')[0]].FirstOrDefault(Other=>Other!=Item&&Other[..Other.LastIndexOf('/')].Equals(Folder,StringComparison.OrdinalIgnoreCase)&&this.Certain.ContainsKey(Other));
            if(Partner!=null){return new(Item,DccAssetUse.Unknown,T($"使用中の {Path.GetFileName(Partner)} と組で使うかもしれない",$"May be used together with {Path.GetFileName(Partner)}, which is in use",$"Puede usarse junto con {Path.GetFileName(Partner)}, que está en uso",$"可能与使用中的 {Path.GetFileName(Partner)} 成组使用",$"사용 중인 {Path.GetFileName(Partner)}과(와) 함께 쓸 수 있음"));}
            if(this.Unread.Count>0){return new(Item,DccAssetUse.Unknown,this.Unread[0]+T(" を読めないので、決められない"," cannot be read, so this cannot be determined"," no se puede leer, así que no se puede decidir"," 无法读取，因此无法判断","을(를) 읽을 수 없어 정할 수 없음"));}
            return new(Item,DccAssetUse.Unused,T("場面、C#、ほかの素材のどこからも指されていない","Not referenced by any scene, C#, or other asset","Ninguna escena, código C# ni otro recurso lo referencia","场景、C#、其他资源均未引用","씬, C#, 다른 에셋 어디에서도 참조되지 않음"));
        }
    }

    /// <summary>付属のファイルの、元の素材。付属でなければ null。</summary>
    internal static string? OwnerOf(string RelativePath)=>RelativePath.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)?RelativePath[..^5]:null;
}
