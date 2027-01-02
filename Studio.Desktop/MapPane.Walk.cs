using AIGameEngine.Maps;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>歩いて試す。歩きの規則は、ゲームの <c>GridMover</c> と同じ <see cref="GridWalk"/>。</summary>
internal sealed partial class MapPane{
    private void StartWalk(){
        if(this.Editing is not {} Edit||this.Tiles is null){return;}
        this.WalkMap=Edit.Map;
        this.WalkFacing=GridDirection.Down;
        var Start=this.Selected.X>=0&&!Edit.Map.IsBlocked(this.Selected.X,this.Selected.Y,this.Tiles)?this.Selected:(X:-1,Y:-1);
        for(var Y=Edit.Map.Height/2;Start.X<0&&Y<Edit.Map.Height;Y++){
            for(var X=Edit.Map.Width/2;Start.X<0&&X<Edit.Map.Width;X++){
                if(!Edit.Map.IsBlocked(X,Y,this.Tiles)){Start=(X,Y);}
            }
        }
        this.Walker=Start.X<0?(0,0):Start;
        this.Canvas.Focus(FocusState.Programmatic);
        this.Message.Text=T("矢印キーで歩けます。地図を押すと、そのマスから始めます。出入口を踏むと行き先の地図へ移ります。","Walk with arrow keys. Click the map to start from that cell. Step on an exit to move to the destination map.","Camine con las flechas. Pulse el mapa para empezar en esa casilla. Pise una salida para ir al mapa de destino.","用方向键行走。点击地图从该格开始。踩到出入口会移到目标地图。","화살표 키로 걷습니다. 지도를 누르면 그 칸에서 시작합니다. 출입구를 밟으면 목적지 지도로 갑니다.");
    }

    private void Walk(GridDirection Direction){
        if(this.WalkMap is not {} Map||this.Tiles is null){return;}
        this.WalkFacing=Direction;
        var (NextX,NextY)=GridWalk.Next(this.Walker.X,this.Walker.Y,Direction);
        if(GridWalk.TryStep(Map,this.Tiles,this.Walker.X,this.Walker.Y,Direction,out var X,out var Y)){
            this.Walker=(X,Y);
            if(Map.EventAt(X,Y) is {Kind:TileMapEventKind.Exit} Exit){this.Travel(Exit);}
            else{this.Message.Text=$"({X},{Y})";}
        }else{
            this.Message.Text=Map.EventAt(NextX,NextY) is {} Event?$"{Event.Name}: {string.Join(" / ",Event.Text)} [{Event.Tag}]":T($"({NextX},{NextY}) は通れません。",$"({NextX},{NextY}) is blocked.",$"({NextX},{NextY}) no se puede pasar.",$"({NextX},{NextY}) 无法通行。",$"({NextX},{NextY})은(는) 지날 수 없습니다.");
        }
        this.Draw();
    }

    private void Travel(TileMapEvent Exit){
        var Relative=this.Maps.Items.OfType<string>().FirstOrDefault(Item=>Path.GetFileNameWithoutExtension(Item)==Exit.ToMap);
        if(Relative is null){this.Message.Text=T($"行き先の地図「{Exit.ToMap}」がありません。",$"Destination map “{Exit.ToMap}” does not exist.",$"No existe el mapa de destino «{Exit.ToMap}».",$"目标地图“{Exit.ToMap}”不存在。",$"목적지 지도 ‘{Exit.ToMap}’이(가) 없습니다.");return;}
        try{
            var Next=Relative==this.MapPath?this.Editing!.Map:TileMapDocument.Parse(File.ReadAllBytes(Path.Combine(this.Root,Relative)));
            if(!Next.Contains(Exit.ToX,Exit.ToY)){this.Message.Text=T("行き先のマスが地図の外です。","The destination cell is outside the map.","La casilla de destino está fuera del mapa.","目标格子在地图外。","목적지 칸이 지도 밖입니다.");return;}
            this.WalkMap=Next;
            this.Walker=(Exit.ToX,Exit.ToY);
            this.WalkFacing=Exit.ToFacing;
            this.Message.Text=T($"{Next.Name} へ移りました。",$"Moved to {Next.Name}.",$"Ahora en {Next.Name}.",$"已移到 {Next.Name}。",$"{Next.Name}(으)로 이동했습니다.")+(Next.IsBlocked(Exit.ToX,Exit.ToY,this.Tiles!)?T(" 行き先が通れないマスです。"," The destination cell is blocked."," La casilla de destino está bloqueada."," 目标是无法通行的格子。"," 목적지가 지날 수 없는 칸입니다."):"");
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or FormatException){
            this.Message.Text=T("行き先の地図を読めません。","Can't read the destination map. ","No se puede leer el mapa de destino. ","无法读取目标地图。","목적지 지도를 읽을 수 없습니다. ")+Error.Message;
        }
    }
}
