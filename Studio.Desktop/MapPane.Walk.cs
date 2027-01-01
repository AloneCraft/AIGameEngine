using AIGameEngine.Maps;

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
        this.Message.Text="矢印キーで歩けます。地図を押すと、そのマスから始めます。出入口を踏むと行き先の地図へ移ります。";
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
            this.Message.Text=Map.EventAt(NextX,NextY) is {} Event?$"{Event.Name}: {string.Join(" / ",Event.Text)} [{Event.Tag}]":$"({NextX},{NextY}) は通れません。";
        }
        this.Draw();
    }

    private void Travel(TileMapEvent Exit){
        var Relative=this.Maps.Items.OfType<string>().FirstOrDefault(Item=>Path.GetFileNameWithoutExtension(Item)==Exit.ToMap);
        if(Relative is null){this.Message.Text=$"行き先の地図「{Exit.ToMap}」がありません。";return;}
        try{
            var Next=Relative==this.MapPath?this.Editing!.Map:TileMapDocument.Parse(File.ReadAllBytes(Path.Combine(this.Root,Relative)));
            if(!Next.Contains(Exit.ToX,Exit.ToY)){this.Message.Text="行き先のマスが地図の外です。";return;}
            this.WalkMap=Next;
            this.Walker=(Exit.ToX,Exit.ToY);
            this.WalkFacing=Exit.ToFacing;
            this.Message.Text=$"{Next.Name} へ移りました。"+(Next.IsBlocked(Exit.ToX,Exit.ToY,this.Tiles!)?" 行き先が通れないマスです。":"");
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or FormatException){
            this.Message.Text="行き先の地図を読めません。"+Error.Message;
        }
    }
}
