namespace AIGameEngine.Authoring.Dcc;

/// <param name="Changed">書き換えた、作った、消したファイル。</param>
/// <param name="Kept">戻さずに残した物と、その理由。</param>
/// <param name="Scenes">ファイルに書いたシーンの前後の文。画面で開いていた物は含まない。</param>
internal sealed record DccRestoreResult(
    string NodeId,
    DccProjectState State,
    IReadOnlyList<DccFileChange> Changed,
    IReadOnlyList<DccRestoreItem> Kept,
    IReadOnlyList<(string Path,string Before,string After)> Scenes){
    /// <summary>結果を、戻した数と残した物が分かる文にする。</summary>
    internal string Describe(){
        var Made=this.Changed.Count(static Change=>Change.Before==null);
        var Removed=this.Changed.Count(static Change=>Change.After==null);
        var Parts=new List<string>();
        if(Made>0){Parts.Add($"{Made} 個を作り直し");}
        if(Removed>0){Parts.Add($"{Removed} 個を消し");}
        if(this.Changed.Count-Made-Removed is >0 and var Written){Parts.Add($"{Written} 個を書き戻し");}
        var Text=Parts.Count==0?"変えたファイルはありません":"ファイル "+string.Join("、",Parts)+"ました";
        if(this.Kept.Count>0){Text+=$"。{this.Kept.Count} 個は残しました（{this.Kept[0].Path}: {this.Kept[0].Note}）";}
        return Text;
    }
}

internal sealed partial class DccHistory{
    /// <summary>履歴で中身を替えた回数。ファイルの場所ごとに数える。</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string,int> Restores=new(StringComparer.OrdinalIgnoreCase);

    /// <summary>このファイルを、この起動の間に、履歴で何回戻したか。道具が、開いた後に替わった物を黙って上書きしないために使う。</summary>
    internal static int RestoresOf(string FullPath)=>Restores.GetValueOrDefault(Path.GetFullPath(FullPath));

    /// <summary>失敗した道具が途中まで書いたファイルを、書く前に戻す。前の記録から後の、まだ記録していない物だけが相手。</summary>
    /// <returns>戻せなかったファイル。</returns>
    internal string[] RevertPending(){
        var Left=new List<DccFileChange>();
        foreach(var Change in this.Log.Take()){
            var Target=this.FullPath(Change.Path);
            try{
                if(DccHistoryStore.StampOf(Target)!=Change.After||Change.Before!=null&&!this.Store.Has(Change.Before)){
                    Left.Add(Change);
                }else if(Change.Before==null){
                    System.IO.File.Delete(Target);
                }else{
                    System.IO.File.WriteAllBytes(Target,this.Store.Read(Change.Before)!);
                }
            }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Left.Add(Change);}
        }
        // 残った物も、後から履歴で戻せるようにする。
        if(Left.Count>0){this.Add("失敗した道具が残した物","Author",static _=>{},Left);}
        return [..Left.Select(static Change=>Change.Path)];
    }

    /// <summary>
    /// 人が直した所の控えを記録に取り、それも含めて戻す案を作る。控えの記録へ切り替えれば、人が直した中身に戻る。
    /// </summary>
    internal DccRestorePlan Force(DccRestorePlan Plan){
        var Edits=Plan.Items.Where(static Item=>Item.HandEdit.Has&&Item.HandEdit.Before!=Item.Current).ToArray();
        foreach(var Edit in Edits){
            if(Edit.Current!=null&&!this.Store.Has(Edit.Current)){throw new InvalidOperationException($"「{Edit.Path}」は大きすぎて控えを取れないため、戻しません。別の場所へ写してから、もう一度戻してください。");}
        }
        if(Edits.Length>0){this.Add("手で直した物の控え","Author",static _=>{},Edits.Select(static Edit=>new DccFileChange(Edit.Path,Edit.HandEdit.Before,Edit.Current)));}
        return Plan.MakeForced();
    }

    /// <summary>
    /// 案のとおりに戻す。書く前に全部を確かめ、途中で失敗したら、書いた物を全部元へ戻してから例外にする。
    /// </summary>
    internal DccRestoreResult Apply(DccRestorePlan Plan,IDccOpenDocuments? Open=null){
        var Work=Plan.Items.Where(static Item=>Item.State==DccRestoreState.Restore).ToArray();
        var Scenes=new List<(string Path,string Before,string After)>();
        var Staged=new List<(DccRestoreItem Item,string FullPath,string? Temporary)>();
        var OnScreen=new List<(string Path,string Before,string After)>();
        var Done=new List<DccRestoreItem>();
        using(WorkspaceLock.AcquireEditLock(this.GameDirectory)){
            try{
                foreach(var Item in Work){
                    var FullPath=this.FullPath(Item.Path);
                    RequireNoLinks(this.GameDirectory,Item.Path);
                    if(IsScene(Item.Path)&&Open?.SceneText(Item.Path) is {} Shown){
                        if(Item.Target==null){throw new InvalidOperationException($"「{Item.Path}」は開いているため、消せません。別のシーンを開いてから戻してください。何も変えていません。");}
                        if(Item.Current==null||this.Store.ReadText(Item.Current)!=Shown){throw Moved(Item.Path);}
                        OnScreen.Add((Item.Path,Shown,this.Store.ReadText(Item.Target)??throw Lost(Item.Path)));
                        continue;
                    }
                    if(DccHistoryStore.StampOf(FullPath)!=Item.Current){throw Moved(Item.Path);}
                    string? Temporary=null;
                    if(Item.Target!=null){
                        var Bytes=this.Store.Read(Item.Target)??throw Lost(Item.Path);
                        if(IsScene(Item.Path)){
                            var Before=Item.Current==null?"":this.Store.ReadText(Item.Current)!;
                            var After=this.Store.ReadText(Item.Target)!;
                            if(Before.Contains('\n',StringComparison.Ordinal)){
                                // 画面から控えた文は、改行の形がファイルと違うことがある。
                                After=GameWorkspace.WithBreaksOf(Before,After);
                                Bytes=new System.Text.UTF8Encoding(false).GetBytes(After);
                            }
                            Scenes.Add((Item.Path,Before,After));
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(FullPath)!);
                        Temporary=Path.Combine(Path.GetDirectoryName(FullPath)!,"."+Guid.NewGuid().ToString("N")+".tmp");
                        Staged.Add((Item,FullPath,Temporary));
                        System.IO.File.WriteAllBytes(Temporary,Bytes);
                    }else{Staged.Add((Item,FullPath,null));}
                }
                foreach(var (Item,FullPath,Temporary) in Staged){
                    if(Temporary==null){System.IO.File.Delete(FullPath);}
                    else{System.IO.File.Move(Temporary,FullPath,overwrite:true);}
                    Done.Add(Item);
                }
                foreach(var (Scene,Before,After) in OnScreen){Open!.ShowScene(Scene,Before,After);}
            }catch(Exception Error)when(!Contracts.ExceptionGuard.IsFatal(Error)){
                var Failed=this.PutBack(Done);
                if(Failed.Count>0){throw new IOException($"{Error.Message} 元へ戻せなかった物があります: {string.Join("、",Failed)}",Error);}
                throw;
            }finally{
                foreach(var (_,_,Temporary) in Staged){
                    if(Temporary!=null){System.IO.File.Delete(Temporary);}
                }
                foreach(var (_,FullPath,_) in Staged){this.RemoveEmptyFolders(FullPath);}
            }
        }
        var Changed=Work.Select(static Item=>new DccFileChange(Item.Path,Item.Current,Item.Target)).ToArray();
        foreach(var Change in Changed){Restores.AddOrUpdate(Path.GetFullPath(this.FullPath(Change.Path)),1,static (_,Count)=>Count+1);}
        string NodeId;
        if(Plan.GoTo is {} Target){
            NodeId=Target;
            this.Tree.SwitchTo(NodeId);
            this.Save();
        }else{
            NodeId=this.Add(Plan.Label,"Author",State=>{
                State.Sections.Clear();
                foreach(var (Section,Entries) in Plan.State.Sections){State.Sections[Section]=new(Entries,StringComparer.Ordinal);}
            },Changed,Cancels:Plan.CancelsPromptId);
        }
        return new(NodeId,Plan.State,Changed,[..Plan.Kept],Scenes);
    }

    private static IOException Moved(string Path_)=>new($"「{Path_}」が、調べた後に変わりました。もう一度戻してください。何も変えていません。");
    private static IOException Lost(string Path_)=>new($"「{Path_}」の控えが見つかりません。何も変えていません。");

    private List<string> PutBack(IReadOnlyList<DccRestoreItem> Done){
        var Failed=new List<string>();
        foreach(var Item in Done.Reverse()){
            var FullPath=this.FullPath(Item.Path);
            try{
                if(Item.Current==null){
                    System.IO.File.Delete(FullPath);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(FullPath)!);
                System.IO.File.WriteAllBytes(FullPath,this.Store.Read(Item.Current)!);
            }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or InvalidDataException){Failed.Add(Item.Path);}
        }
        return Failed;
    }

    /// <summary>空になったフォルダーを消す。Assets や Source のような一番上のフォルダーは残す。</summary>
    private void RemoveEmptyFolders(string FullPath){
        var Root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(this.GameDirectory));
        for(var Folder_=Path.GetDirectoryName(Path.GetFullPath(FullPath));Folder_!=null&&Path.GetDirectoryName(Folder_) is {} Above&&Above.Length>Root.Length;Folder_=Above){
            try{
                if(!Directory.Exists(Folder_)){continue;}
                if(Directory.EnumerateFileSystemEntries(Folder_).Any()){return;}
                Directory.Delete(Folder_);
            }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){return;}
        }
    }

    private static void RequireNoLinks(string GameDirectory,string RelativePath){
        var Current=GameDirectory;
        foreach(var Part in RelativePath.Split('/')){
            Current=Path.Combine(Current,Part);
            if(new FileInfo(Current).LinkTarget!=null){throw new IOException($"「{RelativePath}」はリンク先にあるため、書き換えません。");}
        }
    }

    /// <summary>
    /// シーンの「元に戻す」で物が戻ったのに、そのモデルなどを履歴で消していたら、控えから作り直す。一緒に作った物もまとめて戻す。
    /// </summary>
    /// <returns>作り直したファイル。</returns>
    internal IReadOnlyList<string> BringBack(string SceneText){
        var Made=new List<DccFileChange>();
        foreach(var Node in this.Tree.Nodes.Values.OrderByDescending(static Node=>DccHistoryTree.NumberOf(Node.NodeId))){
            var Missing=Node.Changes.Where(Change=>Change.Before==null&&Change.After!=null&&DccFileLog.IsTracked(Change.Path)&&!IsScene(Change.Path)
                &&!Made.Any(Item=>Item.Path==Change.Path)&&!System.IO.File.Exists(this.FullPath(Change.Path))&&this.Store.Has(Change.After)).ToArray();
            if(Missing.Any(Change=>this.IsUsed(Change.Path,Change.After!,[SceneText]))){Made.AddRange(Missing);}
        }
        if(Made.Count==0){return [];}
        var Plan=new DccRestorePlan{
            Items=[..Made.Select(static Change=>new DccRestoreItem(Change.Path,DccRestoreState.Restore,null,Change.After))],
            State=this.Tree.CurrentState,
            Label="シーンの「元に戻す」に合わせて、素材を戻した",
            MakeForced=static ()=>throw new InvalidOperationException(),
        };
        return [..this.Apply(Plan).Changed.Select(static Change=>Change.Path)];
    }
}
