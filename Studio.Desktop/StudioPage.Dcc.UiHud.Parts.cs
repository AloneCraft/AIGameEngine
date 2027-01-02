using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>右の欄。部品の一覧、選んだ部品の設定、画面全体の設定。</summary>
internal sealed partial class DccUiHudPane{
    private static (string Value,string Shown)[] KindNames=>[
        (DccUiElementDef.Item,T("押す部品","Button","Botón","按钮","버튼")),(DccUiElementDef.Words,T("文字","Text","Texto","文字","글자")),(DccUiElementDef.Gauge,T("目盛り","Gauge","Medidor","量表","게이지")),(DccUiElementDef.Image,T("絵","Image","Imagen","图片","그림"))
    ];
    private static (string Value,string Shown)[] PlaceNames=>[
        ("top-left",T("左上","Top left","Arriba izq.","左上","왼쪽 위")),("top",T("上","Top","Arriba","上","위")),("top-right",T("右上","Top right","Arriba der.","右上","오른쪽 위")),("left",T("左","Left","Izquierda","左","왼쪽")),("center",T("中央","Center","Centro","中央","가운데")),("right",T("右","Right","Derecha","右","오른쪽")),("bottom-left",T("左下","Bottom left","Abajo izq.","左下","왼쪽 아래")),("bottom",T("下","Bottom","Abajo","下","아래")),("bottom-right",T("右下","Bottom right","Abajo der.","右下","오른쪽 아래"))
    ];
    private static (string Value,string Shown)[] MotionNames=>[
        (nameof(DccUiMotionKind.None),T("動かさない","None","Sin movimiento","不动","움직임 없음")),(nameof(DccUiMotionKind.SlideIn),T("横から出る","Slide in","Entrar de lado","从侧面滑入","옆에서 등장")),(nameof(DccUiMotionKind.PopScale),T("ふくらんで出る","Pop in","Aparecer creciendo","弹出放大","부풀며 등장")),
        (nameof(DccUiMotionKind.HitShake),T("減ると揺れる","Shake on decrease","Temblar al bajar","减少时晃动","줄면 흔들림")),(nameof(DccUiMotionKind.FadePulse),T("ゆっくり出る","Fade in","Aparecer despacio","缓慢出现","천천히 등장"))
    ];

    private void Select(DccUiElementDef? Part){
        this.Selected=Part;
        this.FillParts();
        this.FillFields();
        this.Redraw();
    }

    private void FillParts(){
        this.PartsPanel.Children.Clear();
        this.PartsPanel.Children.Add(Ui.Line("layers",T("部品（下ほど手前）","Components (lower is in front)","Componentes (abajo = delante)","组件（越靠下越靠前）","부품(아래일수록 앞)")));
        foreach(var Element in this.Recipe.Elements){
            var Own=Element;
            var Row=DccFields.Tab("panel",Own.Name,()=>this.Select(Own));
            Ui.SetNote(Row,KindNames.FirstOrDefault(Kind=>Kind.Value==Own.Kind).Shown);
            Row.IsChecked=ReferenceEquals(Own,this.Selected);
            Row.HorizontalAlignment=HorizontalAlignment.Stretch;
            Row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            this.PartsPanel.Children.Add(Row);
        }
        var Add=Ui.Button("plus",T("部品を足す","Add component","Añadir componente","添加组件","부품 추가"));
        Add.Click+=(_,_)=>this.ShowKinds(Add);
        var Tools=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Tools.Children.Add(Add);
        Tools.Children.Add(Ui.IconButton("top",T("奥へ","Send backward","Al fondo","后移","뒤로"),()=>this.Move(-1)));
        Tools.Children.Add(Ui.IconButton("down",T("手前へ","Bring forward","Al frente","前移","앞으로"),()=>this.Move(1)));
        Tools.Children.Add(Ui.IconButton("trash",T("部品を消す（元に戻せます）","Delete component (undoable)","Borrar componente (se puede deshacer)","删除组件（可撤销）","부품 삭제(되돌리기 가능)"),this.RemoveSelected));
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
            Name=Stem+Number,Kind=Kind,Text=T("文字","Text","Texto","文字","글자"),Width=MathF.Round(Width*Share),Height=MathF.Round(Height*Share),TextSize=MathF.Max(8f,MathF.Round(36f*Share)),Motion=DccUiMotionKind.None
        };
        if(Kind==DccUiElementDef.Item){Made.ActionEvent=Made.Name+"Pressed";}
        if(Kind==DccUiElementDef.Image){
            Made.Source=this.ImagesInGame().FirstOrDefault().Value??throw new InvalidOperationException(T("ゲームの Assets に、絵（PNG か JPEG）がありません。先に絵を入れてください。","The game's Assets has no image (PNG or JPEG). Add an image first.","No hay imágenes (PNG o JPEG) en Assets del juego. Añada una primero.","游戏的 Assets 中没有图片（PNG 或 JPEG）。请先放入图片。","게임의 Assets에 그림(PNG 또는 JPEG)이 없습니다. 먼저 그림을 넣으세요."));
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
            this.FieldsPanel.Children.Add(DccFields.Note(T("部品を選ぶと、ここで直せます。","Select a component to edit it here.","Seleccione un componente para editarlo aquí.","选择组件后可在此编辑。","부품을 선택하면 여기서 고칠 수 있습니다.")));
            return;
        }
        var Put=this.FieldsPanel.Children;
        this.IsFilling=true;
        Put.Add(Ui.Line("sliders",T("選んだ部品","Selected component","Componente seleccionado","所选组件","선택한 부품")));
        Put.Add(DccFields.Name(T("名前","Name","Nombre","名称","이름"),Part.Name,Next=>{
            this.Set<string>(Value=>Part.Name=Value)(Next);
            this.FillParts();
        }));
        Put.Add(DccFields.Choice(T("種類","Type","Tipo","类型","종류"),KindNames,Part.Kind,Next=>{
            this.Set<string>(Value=>{
                Part.Kind=Value;
                if(Value==DccUiElementDef.Item&&Part.ActionEvent.Length==0){Part.ActionEvent=Part.Name+"Pressed";}
            })(Next);
            this.FillParts();
            this.FillFields();
        }));
        if(Part.Kind==DccUiElementDef.Image){
            Put.Add(DccFields.Choice(T("絵","Image","Imagen","图片","그림"),this.ImagesInGame(),Part.Source,this.Set<string>(Value=>Part.Source=Value)));
        }else{
            Put.Add(DccFields.Text(T("文字","Text","Texto","文字","글자"),Part.Text,this.Set<string>(Value=>Part.Text=Value),HasLines:true));
            if(this.Recipe.TextTable.Length>0){Put.Add(DccFields.Choice(T("言葉の表の名前","Text table key","Clave de la tabla de textos","词表中的名称","단어표의 이름"),this.KeysInTable(Part.TextKey),Part.TextKey,this.Set<string>(Value=>Part.TextKey=Value)));}
        }
        Put.Add(DccFields.Choice(T("基準の場所","Anchor","Anclaje","基准位置","기준 위치"),PlaceNames,Part.Place,Next=>{
            this.Set<string>(Value=>(Part.Place,Part.X,Part.Y)=(Value,Inward(Value,"left","right",this.Files.Canvas.X),Inward(Value,"top","bottom",this.Files.Canvas.Y)))(Next);
            this.FillFields();
        }));
        Put.Add(DccFields.Number(T("右へのずれ","Offset right","Desplaz. derecha","向右偏移","오른쪽 이동"),Part.X,this.Set<float>(Value=>Part.X=Value)));
        Put.Add(DccFields.Number(T("下へのずれ","Offset down","Desplaz. abajo","向下偏移","아래 이동"),Part.Y,this.Set<float>(Value=>Part.Y=Value)));
        Put.Add(DccFields.Number(T("幅","Width","Ancho","宽","너비"),Part.Width,this.Set<float>(Value=>Part.Width=Value)));
        Put.Add(DccFields.Number(T("高さ","Height","Alto","高","높이"),Part.Height,this.Set<float>(Value=>Part.Height=Value)));
        if(Part.Kind!=DccUiElementDef.Image){
            Put.Add(DccFields.Text(T("面の色","Fill color","Color de fondo","底色","면 색"),Part.FillHex,this.Set<string>(Value=>Part.FillHex=Value.Trim()),T("空なら決まりの色。none で塗らない","Empty for default. none for no fill","Vacío: color por defecto. none: sin relleno","留空用默认色。none 表示不填充","비우면 기본색. none이면 칠하지 않음")));
            Put.Add(DccFields.Text(T("字の色","Text color","Color del texto","文字颜色","글자 색"),Part.TextHex,this.Set<string>(Value=>Part.TextHex=Value.Trim()),"#RRGGBB"));
            Put.Add(DccFields.Number(T("字の大きさ","Text size","Tamaño del texto","字号","글자 크기"),Part.TextSize,this.Set<float>(Value=>Part.TextSize=Value)));
        }
        if(Part.Kind is DccUiElementDef.Item or DccUiElementDef.Words){Put.Add(DccFields.Check(T("字を中央にそろえる","Center text","Centrar texto","文字居中","글자 가운데 정렬"),Part.Centered,this.Set<bool>(Value=>Part.Centered=Value)));}
        if(Part.Kind==DccUiElementDef.Item){
            Put.Add(DccFields.Text(T("押したときの合図","Press signal","Señal al pulsar","按下时的信号","눌렀을 때 신호"),Part.ActionEvent,this.Set<string>(Value=>Part.ActionEvent=Value.Trim()),T("C# のイベントの名前","C# event name","Nombre del evento de C#","C# 事件名称","C# 이벤트 이름")));
            Put.Add(DccFields.Check(T("押すとこの画面を閉じる","Close this screen on press","Cerrar esta pantalla al pulsar","按下后关闭此界面","누르면 이 화면 닫기"),Part.ClosesScreen,this.Set<bool>(Value=>Part.ClosesScreen=Value)));
        }
        if(Part.Kind==DccUiElementDef.Gauge){
            Put.Add(DccFields.Text(T("今の値","Current value","Valor actual","当前值","현재 값"),Part.Value,this.Set<string>(Value=>Part.Value=Value.Trim()),T("数か {型.項目}","Number or {型.項目}","Número o {型.項目}","数字或 {型.項目}","숫자 또는 {型.項目}")));
            Put.Add(DccFields.Text(T("上限","Maximum","Máximo","上限","상한"),Part.Maximum,this.Set<string>(Value=>Part.Maximum=Value.Trim()),T("数か {型.項目}","Number or {型.項目}","Número o {型.項目}","数字或 {型.項目}","숫자 또는 {型.項目}")));
        }
        Put.Add(DccFields.Choice(T("出方","Entrance","Aparición","出现方式","등장 방식"),MotionNames,Part.Motion.ToString(),this.Set<string>(Value=>Part.Motion=Enum.Parse<DccUiMotionKind>(Value))));
        this.IsFilling=false;
    }
    /// <summary>基準を変えたときの、端から少し内側の場所。</summary>
    private static float Inward(string Place,string Start,string End,float Length){
        if(Place.Contains(Start,StringComparison.Ordinal)){return MathF.Round(Length*0.05f);}
        if(Place.Contains(End,StringComparison.Ordinal)){return -MathF.Round(Length*0.05f);}
        return 0f;
    }
    private (string Value,string Shown)[] KeysInTable(string Used){
        var Result=new List<(string,string)>{("",T("使わない（上の文字を出す）","Not used (show the text above)","No usar (mostrar el texto de arriba)","不使用（显示上面的文字）","사용 안 함(위 글자 표시)"))};
        try{
            if(this.Files.Read(this.Recipe.TextTable) is {} Bytes){
                Result.AddRange(DccLocalizationEngine.FromTable("表",System.Text.Encoding.UTF8.GetString(Bytes)).Entries.Select(static Entry=>(Entry.Key,Entry.Key)));
            }
        }catch(Exception Error)when(Error is FormatException or InvalidOperationException){
            // 読めない表は、下見の知らせに出る。
        }
        if(Used.Length>0&&!Result.Exists(Item=>Item.Item1==Used)){Result.Add((Used,Used+T("（表に無い）"," (not in table)"," (no está en la tabla)","（表中没有）","(표에 없음)")));}
        return [..Result];
    }

    private void FillScreen(){
        this.ScreenPanel.Children.Clear();
        var Game=this.Host.GameDirectory();
        var Put=this.ScreenPanel.Children;
        this.IsFilling=true;
        Put.Add(Ui.Line("panel",T("画面全体","Whole screen","Pantalla completa","整个界面","화면 전체")));
        Put.Add(DccFields.Text(T("強調の色","Accent color","Color de acento","强调色","강조색"),this.Recipe.AccentHex,this.Set<string>(Value=>this.Recipe.AccentHex=Value.Trim()),"#RRGGBB"));
        Put.Add(DccFields.Text(T("面の色","Panel color","Color del panel","底色","면 색"),this.Recipe.PanelHex,this.Set<string>(Value=>this.Recipe.PanelHex=Value.Trim()),"#RRGGBBAA"));
        Put.Add(DccFields.Text(T("残り少ない色","Low-value color","Color de nivel bajo","余量不足颜色","남은 양 적을 때 색"),this.Recipe.LowHex,this.Set<string>(Value=>this.Recipe.LowHex=Value.Trim()),"#RRGGBB"));
        Put.Add(DccFields.Text(T("背景の色","Background color","Color de fondo","背景色","배경색"),this.Recipe.BackgroundHex,this.Set<string>(Value=>this.Recipe.BackgroundHex=Value.Trim()),T("空なら敷かない","Empty for none","Vacío: sin fondo","留空则不铺","비우면 깔지 않음")));
        Put.Add(DccFields.Choice(T("字体","Font","Fuente","字体","글꼴"),[("",T("自動で選ぶ","Automatic","Automático","自动选择","자동 선택")),..With(DccUiHudFiles.FontsIn(Game),this.Recipe.FontPath)],this.Recipe.FontPath,this.Set<string>(Value=>this.Recipe.FontPath=Value)));
        Put.Add(DccFields.Choice(T("言葉の表","Text table","Tabla de textos","词表","단어표"),[("",T("使わない","None","No usar","不使用","사용 안 함")),..With(DccAssetBridge.TextTablesIn(Game),this.Recipe.TextTable)],this.Recipe.TextTable,Next=>{
            this.Set<string>(Value=>this.Recipe.TextTable=Value)(Next);
            this.FillLanguages();
            this.FillFields();
        }));
        Put.Add(DccFields.Number(T("決定音の高さ","Confirm sound pitch","Tono de confirmar","确认音高","결정음 높이"),this.Recipe.ClickSoundPitchHz,this.Set<float>(Value=>this.Recipe.ClickSoundPitchHz=Value)));
        Put.Add(DccFields.Number(T("閉じる音の高さ","Close sound pitch","Tono de cerrar","关闭音高","닫는 음 높이"),this.Recipe.CancelSoundPitchHz,this.Set<float>(Value=>this.Recipe.CancelSoundPitchHz=Value)));
        Put.Add(DccFields.Check(T("始まったときに出す","Show at start","Mostrar al inicio","开始时显示","시작할 때 표시"),this.Recipe.OpensAtStart,this.Set<bool>(Value=>this.Recipe.OpensAtStart=Value)));
        Put.Add(DccFields.Text(T("開く合図","Open signal","Señal para abrir","打开信号","여는 신호"),this.Recipe.OpenEvent,this.Set<string>(Value=>this.Recipe.OpenEvent=Value.Trim()),T("ほかの画面の合図の名前","Signal name from another screen","Nombre de señal de otra pantalla","其他界面的信号名称","다른 화면의 신호 이름")));
        Put.Add(DccFields.Check(T("「戻る」で閉じる","Close with “Back”","Cerrar con «Atrás»","用“返回”关闭","‘뒤로’로 닫기"),this.Recipe.CancelCloses,this.Set<bool>(Value=>this.Recipe.CancelCloses=Value)));
        Put.Add(DccFields.Check(T("開いている間ゲームを止める","Pause game while open","Pausar el juego mientras esté abierta","打开时暂停游戏","열려 있는 동안 게임 정지"),this.Recipe.PausesGame,this.Set<bool>(Value=>this.Recipe.PausesGame=Value)));
        Put.Add(DccFields.Number(T("重ねる順","Layer order","Orden de capa","叠放顺序","겹치는 순서"),this.Recipe.Layer,this.Set<float>(Value=>this.Recipe.Layer=(int)MathF.Round(Value))));
        Put.Add(DccFields.Note(T("絵の上で部品を選び、引きずって動かせます。長さは短い辺を 1080 とした値です（ドット絵の画面のゲームでは点の数）。","Select and drag components on the picture. Lengths assume a short side of 1080 (dots in pixel-art screens).","Seleccione y arrastre componentes en la imagen. Las medidas suponen un lado corto de 1080 (puntos en juegos de píxeles).","可在画面上选择并拖动组件。长度以短边 1080 为基准（像素画界面的游戏中为点数）。","그림 위에서 부품을 선택해 끌 수 있습니다. 길이는 짧은 변 1080 기준입니다(도트 화면 게임은 점 수).")));
        this.IsFilling=false;
        this.FillLanguages();
    }
    private static IEnumerable<(string Value,string Shown)> With(IReadOnlyList<string> Found,string Used){
        foreach(var Served in Found){yield return (Served,Served);}
        if(Used.Length>0&&!Found.Contains(Used)){yield return (Used,Used+T("（ゲームに無い）"," (not in game)"," (no está en el juego)","（游戏中没有）","(게임에 없음)"));}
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
