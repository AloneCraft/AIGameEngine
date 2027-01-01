using System.Text;
using System.Text.RegularExpressions;
using AIGameEngine.SceneAnalysis;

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
                foreach(var Item in this.ByName[Found.Value]){this.Doubt(Source,Item,"の中に、ファイルの名前がある");}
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
            foreach(var Item in this.ByName[Path.GetFileName(Name)]){this.Doubt(Source,Item,"の中に、ファイルの名前がある");}
            foreach(var Item in this.ByStem[Name]){this.Doubt(Source,Item,"の中に、同じ名前がある");}
            if(this.ByFolder.TryGetValue(Name,out var Inside)){
                foreach(var Item in Inside){this.Doubt(Source,Item,"が、このフォルダーの名前を使っている");}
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
                foreach(var Item in Inside){this.Doubt(Source,Item,"が、このフォルダーを指している");}
                return;
            }
            foreach(var Item in this.Paths){
                if(Rest.Length>7&&Item.StartsWith(Rest,StringComparison.OrdinalIgnoreCase)){this.Doubt(Source,Item,"が、この名前の前半を使っている");}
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
                if(Test.IsMatch(Name(Item))){this.Doubt(Source,Item,"が組み立てる名前に当てはまる");}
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
                    foreach(var Item in Inside){this.Doubt(Source,Item,"が、このフォルダーの素材の一覧を使っている");}
                    return;
                }
            }
            if(Names.Length==1){
                foreach(var Item in this.Paths){this.Doubt(Source,Item,"が、素材の一覧をまとめて使っている");}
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
            if(Same.Length==0){Problem="同じ名前の素材が、ほかの場所にもありません。";}
            else if(Same.Length>1){Problem=$"同じ名前の素材が {Same.Length} 個あり、どれか決められません。";}
            else if(Source.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){Problem="C# は自動で書き換えません。自分で直してください。";}
            this.Broken[(Source,Target)]=new(Source,Target,Same.Length==1?Same[0]:null,Problem);
        }

        internal DccAssetDependencyReport Finish(){
            if(this.RootTaker!=null&&this.Lister!=null){
                foreach(var Item in this.Paths){this.Doubt(this.Lister,Item,"が、素材のフォルダーの中身を並べて使っているかもしれない");}
            }
            var Uses=new Dictionary<string,DccAssetUseEntry>(StringComparer.OrdinalIgnoreCase);
            foreach(var Item in this.Paths){Uses[Item]=this.Judge(Item);}
            foreach(var Item in this.Paths){
                var Owner=OwnerOf(Item);
                if(Owner==null){continue;}
                // 付属のファイルは、元の素材と同じ扱いにする
                if(Uses.TryGetValue(Owner,out var Above)){Uses[Item]=new(Item,Above.Use,$"{Path.GetFileName(Owner)} の付属");}
                else{Uses[Item]=new(Item,DccAssetUse.Unknown,"元の素材が見つからない付属のファイル");}
            }
            var Assets=this.Paths.Select(Item=>Uses[Item]).ToArray();
            int Count(DccAssetUse Use)=>Assets.Count(Item=>Item.Use==Use);
            var Summary=$"素材 {Assets.Length} 個：使用中 {Count(DccAssetUse.Used)}、編集用の元データ {Count(DccAssetUse.EditingSource)}、不明 {Count(DccAssetUse.Unknown)}、未使用 {Count(DccAssetUse.Unused)}。参照切れ {this.Broken.Count} 件。";
            if(this.Unread.Count>0){Summary+=$"読めないファイルが {this.Unread.Count} 個あるため、未使用とは決めません。";}
            return new(Assets.Length,this.Edges.Count,[..this.Edges.Values],[..this.Broken.Values],Assets,this.Unread,Summary);
        }

        private DccAssetUseEntry Judge(string Item){
            if(this.Certain.TryGetValue(Item,out var Source)){return new(Item,DccAssetUse.Used,Source+" が使っている");}
            if(this.Editing.Contains(Item)||IsEditingSource(Item)){return new(Item,DccAssetUse.EditingSource,"道具で続きを編集するための元データ");}
            if(this.Doubtful.TryGetValue(Item,out var Why)){return new(Item,DccAssetUse.Unknown,Why);}
            if(!Judged.Any(Suffix=>Item.EndsWith(Suffix,StringComparison.OrdinalIgnoreCase))){return new(Item,DccAssetUse.Unknown,"使い道を決められない形式");}
            var Folder=Item[..Item.LastIndexOf('/')];
            var Partner=this.ByStem[Path.GetFileName(Item).Split('.')[0]].FirstOrDefault(Other=>Other!=Item&&Other[..Other.LastIndexOf('/')].Equals(Folder,StringComparison.OrdinalIgnoreCase)&&this.Certain.ContainsKey(Other));
            if(Partner!=null){return new(Item,DccAssetUse.Unknown,$"使用中の {Path.GetFileName(Partner)} と組で使うかもしれない");}
            if(this.Unread.Count>0){return new(Item,DccAssetUse.Unknown,this.Unread[0]+" を読めないので、決められない");}
            return new(Item,DccAssetUse.Unused,"場面、C#、ほかの素材のどこからも指されていない");
        }
    }

    /// <summary>付属のファイルの、元の素材。付属でなければ null。</summary>
    internal static string? OwnerOf(string RelativePath)=>RelativePath.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)?RelativePath[..^5]:null;
}
