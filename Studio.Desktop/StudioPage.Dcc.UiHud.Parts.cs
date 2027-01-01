using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>右の欄。部品の一覧、選んだ部品の設定、画面全体の設定。</summary>
internal sealed partial class DccUiHudPane{
    private static readonly (string Value,string Shown)[] KindNames=[
        (DccUiElementDef.Item,"押す部品"),(DccUiElementDef.Words,"文字"),(DccUiElementDef.Gauge,"目盛り"),(DccUiElementDef.Image,"絵")
    ];
    private static readonly (string Value,string Shown)[] PlaceNames=[
        ("top-left","左上"),("top","上"),("top-right","右上"),("left","左"),("center","中央"),("right","右"),("bottom-left","左下"),("bottom","下"),("bottom-right","右下")
    ];
    private static readonly (string Value,string Shown)[] MotionNames=[
        (nameof(DccUiMotionKind.None),"動かさない"),(nameof(DccUiMotionKind.SlideIn),"横から出る"),(nameof(DccUiMotionKind.PopScale),"ふくらんで出る"),
        (nameof(DccUiMotionKind.HitShake),"減ると揺れる"),(nameof(DccUiMotionKind.FadePulse),"ゆっくり出る")
    ];

    private void Select(DccUiElementDef? Part){
        this.Selected=Part;
        this.FillParts();
        this.FillFields();
        this.Redraw();
    }

    private void FillParts(){
        this.PartsPanel.Children.Clear();
        this.PartsPanel.Children.Add(Ui.Line("layers","部品（下ほど手前）"));
        foreach(var Element in this.Recipe.Elements){
            var Own=Element;
            var Row=DccFields.Tab("panel",Own.Name,()=>this.Select(Own));
            Ui.SetNote(Row,KindNames.FirstOrDefault(Kind=>Kind.Value==Own.Kind).Shown);
            Row.IsChecked=ReferenceEquals(Own,this.Selected);
            Row.HorizontalAlignment=HorizontalAlignment.Stretch;
            Row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            this.PartsPanel.Children.Add(Row);
        }
        var Add=Ui.Button("plus","部品を足す");
        Add.Click+=(_,_)=>this.ShowKinds(Add);
        var Tools=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Tools.Children.Add(Add);
        Tools.Children.Add(Ui.IconButton("top","奥へ",()=>this.Move(-1)));
        Tools.Children.Add(Ui.IconButton("down","手前へ",()=>this.Move(1)));
        Tools.Children.Add(Ui.IconButton("trash","部品を消す（元に戻せます）",this.RemoveSelected));
        this.PartsPanel.Children.Add(Tools);
    }

    private void ShowKinds(FrameworkElement Anchor){
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        var Popup=Ui.Flyout(Panel);
        foreach(var (Kind,Shown) in KindNames){
            Panel.Children.Add(Ui.Button("plus",Shown,()=>{
                Popup.Hide();
                DccRecipeBar.Attempt(this.Host.Notify,()=>this.AddPart(Kind));
            }));
        }
        Popup.ShowAt(Anchor);
    }
    private void AddPart(string Kind){
        var Share=Math.Min(1f,Math.Min(this.Files.Canvas.X,this.Files.Canvas.Y)/1080f);
        var (Stem,Width,Height)=Kind switch{
            DccUiElementDef.Words=>("Text",560f,96f),
            DccUiElementDef.Gauge=>("Gauge",560f,72f),
            DccUiElementDef.Image=>("Image",256f,256f),
            _=>("Button",560f,96f)
        };
        var Number=1;
        while(this.Recipe.Elements.Exists(Element=>Element.Name==Stem+Number)){Number++;}
        var Made=new DccUiElementDef{
            Name=Stem+Number,Kind=Kind,Text="文字",Width=MathF.Round(Width*Share),Height=MathF.Round(Height*Share),TextSize=MathF.Max(8f,MathF.Round(36f*Share)),Motion=DccUiMotionKind.None
        };
        if(Kind==DccUiElementDef.Item){Made.ActionEvent=Made.Name+"Pressed";}
        if(Kind==DccUiElementDef.Image){
            Made.Source=this.ImagesInGame().FirstOrDefault().Value??throw new InvalidOperationException("ゲームの Assets に、絵（PNG か JPEG）がありません。先に絵を入れてください。");
        }
        this.Keep();
        this.Recipe.Elements.Add(Made);
        this.MarkEdited();
        this.Select(Made);
    }
    private (string Value,string Shown)[] ImagesInGame(){
        var Game=this.Host.GameDirectory();
        var Assets=Path.Combine(Game,"Assets");
        if(!Directory.Exists(Assets)){return [];}
        return [..Directory.EnumerateFiles(Assets,"*",SearchOption.AllDirectories)
            .Where(static Full=>Path.GetExtension(Full).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg")
            .Select(Full=>Path.GetRelativePath(Game,Full).Replace('\\','/')).Order(StringComparer.Ordinal).Select(static Served=>(Served,Served["Assets/".Length..]))];
    }

    private void Move(int Step){
        if(this.Selected is not {} Part){return;}
        var From=this.Recipe.Elements.IndexOf(Part);
        var To=From+Step;
        if(From<0||To<0||To>=this.Recipe.Elements.Count){return;}
        this.Keep();
        this.Recipe.Elements.RemoveAt(From);
        this.Recipe.Elements.Insert(To,Part);
        this.MarkEdited();
        this.Select(Part);
    }
    private void RemoveSelected(){
        if(this.Selected is not {} Part){return;}
        this.Keep();
        var Index=this.Recipe.Elements.IndexOf(Part);
        this.Recipe.Elements.Remove(Part);
        this.MarkEdited();
        this.Select(this.Recipe.Elements.ElementAtOrDefault(Math.Min(Index,this.Recipe.Elements.Count-1)));
    }

    /// <summary>欄の変更を、元に戻せるように覚えてから当てる。</summary>
    private Action<T> Set<T>(Action<T> Write)=>Value=>{
        if(this.IsFilling){return;}
        this.Keep();
        Write(Value);
        this.Edited();
    };

    private void FillFields(){
        this.FieldsPanel.Children.Clear();
        if(this.Selected is not {} Part){
            this.FieldsPanel.Children.Add(DccFields.Note("部品を選ぶと、ここで直せます。"));
            return;
        }
        var Put=this.FieldsPanel.Children;
        this.IsFilling=true;
        Put.Add(Ui.Line("sliders","選んだ部品"));
        Put.Add(DccFields.Name("名前",Part.Name,Next=>{
            this.Set<string>(Value=>Part.Name=Value)(Next);
            this.FillParts();
        }));
        Put.Add(DccFields.Choice("種類",KindNames,Part.Kind,Next=>{
            this.Set<string>(Value=>{
                Part.Kind=Value;
                if(Value==DccUiElementDef.Item&&Part.ActionEvent.Length==0){Part.ActionEvent=Part.Name+"Pressed";}
            })(Next);
            this.FillParts();
            this.FillFields();
        }));
        if(Part.Kind==DccUiElementDef.Image){
            Put.Add(DccFields.Choice("絵",this.ImagesInGame(),Part.Source,this.Set<string>(Value=>Part.Source=Value)));
        }else{
            Put.Add(DccFields.Text("文字",Part.Text,this.Set<string>(Value=>Part.Text=Value),HasLines:true));
            if(this.Recipe.TextTable.Length>0){Put.Add(DccFields.Choice("言葉の表の名前",this.KeysInTable(Part.TextKey),Part.TextKey,this.Set<string>(Value=>Part.TextKey=Value)));}
        }
        Put.Add(DccFields.Choice("基準の場所",PlaceNames,Part.Place,Next=>{
            this.Set<string>(Value=>(Part.Place,Part.X,Part.Y)=(Value,Inward(Value,"left","right",this.Files.Canvas.X),Inward(Value,"top","bottom",this.Files.Canvas.Y)))(Next);
            this.FillFields();
        }));
        Put.Add(DccFields.Number("右へのずれ",Part.X,this.Set<float>(Value=>Part.X=Value)));
        Put.Add(DccFields.Number("下へのずれ",Part.Y,this.Set<float>(Value=>Part.Y=Value)));
        Put.Add(DccFields.Number("幅",Part.Width,this.Set<float>(Value=>Part.Width=Value)));
        Put.Add(DccFields.Number("高さ",Part.Height,this.Set<float>(Value=>Part.Height=Value)));
        if(Part.Kind!=DccUiElementDef.Image){
            Put.Add(DccFields.Text("面の色",Part.FillHex,this.Set<string>(Value=>Part.FillHex=Value.Trim()),"空なら決まりの色。none で塗らない"));
            Put.Add(DccFields.Text("字の色",Part.TextHex,this.Set<string>(Value=>Part.TextHex=Value.Trim()),"#RRGGBB"));
            Put.Add(DccFields.Number("字の大きさ",Part.TextSize,this.Set<float>(Value=>Part.TextSize=Value)));
        }
        if(Part.Kind is DccUiElementDef.Item or DccUiElementDef.Words){Put.Add(DccFields.Check("字を中央にそろえる",Part.Centered,this.Set<bool>(Value=>Part.Centered=Value)));}
        if(Part.Kind==DccUiElementDef.Item){
            Put.Add(DccFields.Text("押したときの合図",Part.ActionEvent,this.Set<string>(Value=>Part.ActionEvent=Value.Trim()),"C# のイベントの名前"));
            Put.Add(DccFields.Check("押すとこの画面を閉じる",Part.ClosesScreen,this.Set<bool>(Value=>Part.ClosesScreen=Value)));
        }
        if(Part.Kind==DccUiElementDef.Gauge){
            Put.Add(DccFields.Text("今の値",Part.Value,this.Set<string>(Value=>Part.Value=Value.Trim()),"数か {型.項目}"));
            Put.Add(DccFields.Text("上限",Part.Maximum,this.Set<string>(Value=>Part.Maximum=Value.Trim()),"数か {型.項目}"));
        }
        Put.Add(DccFields.Choice("出方",MotionNames,Part.Motion.ToString(),this.Set<string>(Value=>Part.Motion=Enum.Parse<DccUiMotionKind>(Value))));
        this.IsFilling=false;
    }
    /// <summary>基準を変えたときの、端から少し内側の場所。</summary>
    private static float Inward(string Place,string Start,string End,float Length){
        if(Place.Contains(Start,StringComparison.Ordinal)){return MathF.Round(Length*0.05f);}
        if(Place.Contains(End,StringComparison.Ordinal)){return -MathF.Round(Length*0.05f);}
        return 0f;
    }
    private (string Value,string Shown)[] KeysInTable(string Used){
        var Result=new List<(string,string)>{("","使わない（上の文字を出す）")};
        try{
            if(this.Files.Read(this.Recipe.TextTable) is {} Bytes){
                Result.AddRange(DccLocalizationEngine.FromTable("表",System.Text.Encoding.UTF8.GetString(Bytes)).Entries.Select(static Entry=>(Entry.Key,Entry.Key)));
            }
        }catch(Exception Error)when(Error is FormatException or InvalidOperationException){
            // 読めない表は、下見の知らせに出る。
        }
        if(Used.Length>0&&!Result.Exists(Item=>Item.Item1==Used)){Result.Add((Used,Used+"（表に無い）"));}
        return [..Result];
    }

    private void FillScreen(){
        this.ScreenPanel.Children.Clear();
        var Game=this.Host.GameDirectory();
        var Put=this.ScreenPanel.Children;
        this.IsFilling=true;
        Put.Add(Ui.Line("panel","画面全体"));
        Put.Add(DccFields.Text("強調の色",this.Recipe.AccentHex,this.Set<string>(Value=>this.Recipe.AccentHex=Value.Trim()),"#RRGGBB"));
        Put.Add(DccFields.Text("面の色",this.Recipe.PanelHex,this.Set<string>(Value=>this.Recipe.PanelHex=Value.Trim()),"#RRGGBBAA"));
        Put.Add(DccFields.Text("残り少ない色",this.Recipe.LowHex,this.Set<string>(Value=>this.Recipe.LowHex=Value.Trim()),"#RRGGBB"));
        Put.Add(DccFields.Text("背景の色",this.Recipe.BackgroundHex,this.Set<string>(Value=>this.Recipe.BackgroundHex=Value.Trim()),"空なら敷かない"));
        Put.Add(DccFields.Choice("字体",[("","自動で選ぶ"),..With(DccUiHudFiles.FontsIn(Game),this.Recipe.FontPath)],this.Recipe.FontPath,this.Set<string>(Value=>this.Recipe.FontPath=Value)));
        Put.Add(DccFields.Choice("言葉の表",[("","使わない"),..With(DccAssetBridge.TextTablesIn(Game),this.Recipe.TextTable)],this.Recipe.TextTable,Next=>{
            this.Set<string>(Value=>this.Recipe.TextTable=Value)(Next);
            this.FillLanguages();
            this.FillFields();
        }));
        Put.Add(DccFields.Number("決定音の高さ",this.Recipe.ClickSoundPitchHz,this.Set<float>(Value=>this.Recipe.ClickSoundPitchHz=Value)));
        Put.Add(DccFields.Number("閉じる音の高さ",this.Recipe.CancelSoundPitchHz,this.Set<float>(Value=>this.Recipe.CancelSoundPitchHz=Value)));
        Put.Add(DccFields.Check("始まったときに出す",this.Recipe.OpensAtStart,this.Set<bool>(Value=>this.Recipe.OpensAtStart=Value)));
        Put.Add(DccFields.Text("開く合図",this.Recipe.OpenEvent,this.Set<string>(Value=>this.Recipe.OpenEvent=Value.Trim()),"ほかの画面の合図の名前"));
        Put.Add(DccFields.Check("「戻る」で閉じる",this.Recipe.CancelCloses,this.Set<bool>(Value=>this.Recipe.CancelCloses=Value)));
        Put.Add(DccFields.Check("開いている間ゲームを止める",this.Recipe.PausesGame,this.Set<bool>(Value=>this.Recipe.PausesGame=Value)));
        Put.Add(DccFields.Number("重ねる順",this.Recipe.Layer,this.Set<float>(Value=>this.Recipe.Layer=(int)MathF.Round(Value))));
        Put.Add(DccFields.Note("絵の上で部品を選び、引きずって動かせます。長さは短い辺を 1080 とした値です（ドット絵の画面のゲームでは点の数）。"));
        this.IsFilling=false;
        this.FillLanguages();
    }
    private static IEnumerable<(string Value,string Shown)> With(IReadOnlyList<string> Found,string Used){
        foreach(var Served in Found){yield return (Served,Served);}
        if(Used.Length>0&&!Found.Contains(Used)){yield return (Used,Used+"（ゲームに無い）");}
    }
    private void FillLanguages(){
        this.IsFilling=true;
        this.LanguageBox.Items.Clear();
        try{
            if(this.Recipe.TextTable.Length>0&&this.Files.Read(this.Recipe.TextTable) is {} Bytes){
                foreach(var Name in AIGameEngine.Ui.TextTable.Parse(Bytes).Languages){this.LanguageBox.Items.Add(Name);}
            }
        }catch(FormatException){
            // 読めない表は、下見の知らせに出る。
        }
        if(!this.LanguageBox.Items.Contains(this.ShownLanguage)){this.ShownLanguage=this.LanguageBox.Items.FirstOrDefault() as string??"";}
        this.LanguageBox.SelectedItem=this.ShownLanguage;
        this.LanguageBox.Visibility=this.LanguageBox.Items.Count>0?Visibility.Visible:Visibility.Collapsed;
        this.IsFilling=false;
    }
}
