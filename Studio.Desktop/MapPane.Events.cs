using AIGameEngine.Maps;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>出来事の欄。まだ置いていない入力は、黙って捨てない。</summary>
internal sealed partial class MapPane{
    private readonly record struct EventInput(string Id,string Name,int Kind,int Tile,bool Solid,string Text,string ToMap,int ToX,int ToY,int Facing,string Tag);
    /// <summary>欄に出したときの内容。今の内容と違えば、置いていない入力がある。</summary>
    private EventInput Shown;
    private bool FormDirty=>this.Editing is not null&&this.Selected.X>=0&&this.ReadForm()!=this.Shown;

    private EventInput ReadForm()=>new(this.EventId.Text,this.EventName.Text,this.Kind.SelectedIndex,this.EventTile.SelectedIndex,this.Solid.IsChecked==true,
        Lines(this.EventText.Text),this.ToMap.SelectedItem as string??"",Whole(this.ToX),Whole(this.ToY),this.Facing.SelectedIndex,this.EventTag.Text);
    private static string Lines(string Text)=>Text.Replace("\r\n","\n").Replace('\r','\n');
    private static int Whole(NumberBox Box)=>double.IsFinite(Box.Value)?(int)Box.Value:0;

    private void WatchForm(){
        foreach(var Box in new[]{this.EventId,this.EventName,this.EventText,this.EventTag}){Box.TextChanged+=(_,_)=>this.NotifyUnsaved();}
        foreach(var Box in new[]{this.Kind,this.EventTile,this.ToMap,this.Facing}){Box.SelectionChanged+=(_,_)=>this.NotifyUnsaved();}
        foreach(var Box in new[]{this.ToX,this.ToY}){Box.ValueChanged+=(_,_)=>this.NotifyUnsaved();}
        this.Solid.Checked+=(_,_)=>this.NotifyUnsaved();
        this.Solid.Unchecked+=(_,_)=>this.NotifyUnsaved();
    }

    private void ResetForm(){
        if(this.Editing is null||this.Selected.X<0){this.Message.Text=T("先に地図のマスを選んでください。","Select a map cell first.","Seleccione primero una casilla.","请先选择地图格子。","먼저 지도 칸을 선택하세요.");return;}
        this.Select(this.Selected.X,this.Selected.Y);
        this.NotifyUnsaved();
    }

    private void Select(int X,int Y){
        this.Selected=(X,Y);
        var Event=this.Editing!.Map.EventAt(X,Y);
        this.EventId.Text=Event?.Id??T($"出来事{X}-{Y}",$"event{X}-{Y}",$"evento{X}-{Y}",$"事件{X}-{Y}",$"이벤트{X}-{Y}");
        this.EventName.Text=Event?.Name??"";
        this.Kind.SelectedIndex=(int)(Event?.Kind??TileMapEventKind.Talk);
        var Tile=Event is {Tile:not '\0'}?this.Tiles!.Tiles.FindIndex(One=>One.Symbol==Event.Tile)+1:0;
        this.EventTile.SelectedIndex=Math.Max(Tile,0);
        this.Solid.IsChecked=Event?.Solid??false;
        this.EventText.Text=Event is null?"":string.Join("\r\r",Event.Text.Select(static Page=>Page.Replace('\n','\r')));
        this.ToMap.SelectedItem=Event?.ToMap;
        this.ToX.Value=Event?.ToX??0;
        this.ToY.Value=Event?.ToY??0;
        this.Facing.SelectedIndex=(int)(Event?.ToFacing??GridDirection.Down);
        this.EventTag.Text=Event?.Tag??"";
        this.Shown=this.ReadForm();
        this.Message.Text=Event is null?T($"({X},{Y}) に出来事を置けます。",$"You can place an event at ({X},{Y}).",$"Puede poner un evento en ({X},{Y}).",$"可在 ({X},{Y}) 放置事件。",$"({X},{Y})에 이벤트를 놓을 수 있습니다."):T($"({X},{Y}) の出来事「{Event.Id}」を直せます。",$"Editing event “{Event.Id}” at ({X},{Y}).",$"Puede editar el evento «{Event.Id}» en ({X},{Y}).",$"可编辑 ({X},{Y}) 的事件“{Event.Id}”。",$"({X},{Y})의 이벤트 ‘{Event.Id}’를 고칠 수 있습니다.");
    }

    private void PlaceEvent(){
        if(this.Editing is not {} Edit||this.Selected.X<0){this.Message.Text=T("先に地図のマスを選んでください。","Select a map cell first.","Seleccione primero una casilla.","请先选择地图格子。","먼저 지도 칸을 선택하세요.");return;}
        var Old=Edit.Map.EventAt(this.Selected.X,this.Selected.Y);
        var Kind=(TileMapEventKind)Math.Max(this.Kind.SelectedIndex,0);
        if(Kind==TileMapEventKind.Exit&&this.ToMap.SelectedItem is not string){this.Message.Text=T("出入口には、行き先の地図を選んでください。","For an exit, choose the destination map.","Para una salida, elija el mapa de destino.","出入口请选择目标地图。","출입구는 목적지 지도를 선택하세요.");return;}
        var Event=new TileMapEvent{
            Id=this.EventId.Text.Trim(),Name=this.EventName.Text.Trim(),X=this.Selected.X,Y=this.Selected.Y,Kind=Kind,
            Tile=this.EventTile.SelectedIndex>0?this.Tiles!.Tiles[this.EventTile.SelectedIndex-1].Symbol:'\0',Solid=this.Solid.IsChecked==true,
            Text=[.. Lines(this.EventText.Text).Split("\n\n",StringSplitOptions.RemoveEmptyEntries).Select(static Page=>Page.Trim('\n'))],
            ToMap=this.ToMap.SelectedItem as string??"",ToX=Whole(this.ToX),ToY=Whole(this.ToY),
            ToFacing=(GridDirection)Math.Max(this.Facing.SelectedIndex,0),Tag=this.EventTag.Text.Trim(),
        };
        //消したり置き換えたりする前に、置けるかを確かめる。
        if(Event.Id.Length==0){this.Message.Text=T("識別名を入れてください。何も変えていません。","Enter an ID. Nothing was changed.","Escriba un identificador. No se cambió nada.","请输入标识名。未做任何更改。","식별 이름을 입력하세요. 아무것도 바꾸지 않았습니다.");return;}
        if(Edit.Map.Events.Exists(Other=>Other.Id==Event.Id&&(Other.X,Other.Y)!=this.Selected)){this.Message.Text=T($"識別名「{Event.Id}」は別のマスで使っています。何も変えていません。",$"ID “{Event.Id}” is used on another cell. Nothing was changed.",$"El identificador «{Event.Id}» se usa en otra casilla. No se cambió nada.",$"标识名“{Event.Id}”已在其他格子使用。未做任何更改。",$"식별 이름 ‘{Event.Id}’은(는) 다른 칸에서 쓰고 있습니다. 아무것도 바꾸지 않았습니다.");return;}
        var Placed=Old is null||Old.Id==Event.Id?Edit.Place(Event):Edit.Replace(Old.Id,Event);
        if(!Placed){this.Message.Text=T("出来事を置けません。何も変えていません。","Can't place the event. Nothing was changed.","No se puede poner el evento. No se cambió nada.","无法放置事件。未做任何更改。","이벤트를 놓을 수 없습니다. 아무것도 바꾸지 않았습니다.");return;}
        this.Select(Event.X,Event.Y);
        this.Draw();
        this.Message.Text=T($"出来事「{Event.Id}」を置きました。",$"Placed event “{Event.Id}”.",$"Evento «{Event.Id}» colocado.",$"已放置事件“{Event.Id}”。",$"이벤트 ‘{Event.Id}’를 놓았습니다.");
    }

    private void RemoveEvent(){
        if(this.Editing is not {} Edit||Edit.Map.EventAt(this.Selected.X,this.Selected.Y) is not {} Event||!Edit.Remove(Event.Id)){
            this.Message.Text=T("このマスには、消す出来事がありません。","This cell has no event to delete.","Esta casilla no tiene eventos que borrar.","此格子没有可删除的事件。","이 칸에는 지울 이벤트가 없습니다.");
            return;
        }
        this.Select(this.Selected.X,this.Selected.Y);
        this.Draw();
        this.Message.Text=T($"出来事「{Event.Id}」を消しました。「元に戻す」で戻せます。",$"Deleted event “{Event.Id}”. Use “Undo” to restore.",$"Evento «{Event.Id}» borrado. Puede recuperarlo con «Deshacer».",$"已删除事件“{Event.Id}”。可用“撤销”恢复。",$"이벤트 ‘{Event.Id}’를 지웠습니다. ‘실행 취소’로 되돌릴 수 있습니다.");
    }
}
