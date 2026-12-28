using AIGameEngine.Numerics;
namespace AIGameEngine.Navigation.Cook;

internal static partial class NavMeshBuilder {
    private sealed partial class Build {
        public void BuildCompactHeightfield(){
            this.CellStart=new int[this.Width*this.Depth];
            this.CellCount=new int[this.Width*this.Depth];
            List<int>Floors=[];
            List<int>Clearances=[];
            List<int>Areas=[];
            for(var Cell=0;Cell<this.Columns.Length;Cell++){
                this.CellStart[Cell]=Floors.Count;
                var Column=this.Columns[Cell];
                if(Column is null){ continue; }
                for(var Index=0;Index<Column.Count;Index++){
                    var Span=Column[Index];
                    if(Span.Area==NoArea){ continue; }
                    var Top=Index+1<Column.Count?Column[Index+1].Min:TopLimit;
                    Floors.Add(Span.Max);
                    Clearances.Add(Top-Span.Max);
                    Areas.Add(Span.Area);
                    this.CellCount[Cell]++;
                }
            }
            this.SpanY=[.. Floors];
            this.SpanClearance=[.. Clearances];
            this.SpanArea=[.. Areas];
            this.SpanConnection=new int[Floors.Count*4];
            Array.Fill(this.SpanConnection,-1);
            for(var Z=0;Z<this.Depth;Z++){
                for(var X=0;X<this.Width;X++){
                    var Cell=X+Z*this.Width;
                    for(var Index=this.CellStart[Cell];Index<this.CellStart[Cell]+this.CellCount[Cell];Index++){
                        for(var Direction=0;Direction<4;Direction++){
                            var NeighbourX=X+DirectionX[Direction];
                            var NeighbourZ=Z+DirectionZ[Direction];
                            if(NeighbourX<0||NeighbourZ<0||NeighbourX>=this.Width||NeighbourZ>=this.Depth){ continue; }
                            var NeighbourCell=NeighbourX+NeighbourZ*this.Width;
                            for(var Other=this.CellStart[NeighbourCell];Other<this.CellStart[NeighbourCell]+this.CellCount[NeighbourCell];Other++){
                                var Bottom=Math.Max(this.SpanY[Index],this.SpanY[Other]);
                                var Top=Math.Min(this.SpanY[Index]+this.SpanClearance[Index],this.SpanY[Other]+this.SpanClearance[Other]);
                                if(Top-Bottom>=this.WalkableHeight&&Math.Abs(this.SpanY[Other]-this.SpanY[Index])<=this.WalkableClimb){
                                    this.SpanConnection[Index*4+Direction]=Other;
                                    break;
                                }
                            }
                        }
                    }
                }
            }
        }
        // ---- 4. 半径ぶん縁から離す ----
        /// <summary>
        /// 縁(4方向のどれかに接続の無い span)からの距離を、直交 2・斜め 3(= 半セルを1とした 2/3 の距離変換)で求め、半径に届かない span を外す(Recast の rcErodeWalkableArea)。
        /// 縁の span 自身も外れる。
        /// </summary>
        public void Erode(){
            if(this.WalkableRadius<=0){ return; }
            var Count=this.SpanY.Length;
            var Distance=new int[Count];
            Array.Fill(Distance,255);
            for(var Index=0;Index<Count;Index++){
                if(this.SpanArea[Index]==NoArea){
                    Distance[Index]=0;
                    continue;
                }
                var Neighbours=0;
                for(var Direction=0;Direction<4;Direction++){
                    var Other=this.SpanConnection[Index*4+Direction];
                    if(Other>=0&&this.SpanArea[Other]!=NoArea){ Neighbours++; }
                }
                if(Neighbours!=4){ Distance[Index]=0; }
            }
            for(var Z=0;Z<this.Depth;Z++){
                for(var X=0;X<this.Width;X++){
                    var Cell=X+Z*this.Width;
                    for(var Index=this.CellStart[Cell];Index<this.CellStart[Cell]+this.CellCount[Cell];Index++){
                        this.Relax(Distance,Index,0,3);
                        this.Relax(Distance,Index,3,2);
                    }
                }
            }
            for(var Z=this.Depth-1;Z>=0;Z--){
                for(var X=this.Width-1;X>=0;X--){
                    var Cell=X+Z*this.Width;
                    for(var Index=this.CellStart[Cell]+this.CellCount[Cell]-1;Index>=this.CellStart[Cell];Index--){
                        this.Relax(Distance,Index,2,1);
                        this.Relax(Distance,Index,1,0);
                    }
                }
            }
            var Threshold=this.WalkableRadius*2;
            for(var Index=0;Index<Count;Index++){
                if(Distance[Index]<Threshold){ this.SpanArea[Index]=NoArea; }
            }
        }
        /// <summary>方向<paramref name="Direction"/>の隣(+2)と、その隣の<paramref name="DiagonalDirection"/>の隣(+3)から、距離を縮める。</summary>
        private void Relax(int[]Distance,int Index,int Direction,int DiagonalDirection){
            var Other=this.SpanConnection[Index*4+Direction];
            if(Other<0){ return; }
            Distance[Index]=Math.Min(Distance[Index],Math.Min(Distance[Other]+2,255));
            var Diagonal=this.SpanConnection[Other*4+DiagonalDirection];
            if(Diagonal>=0){ Distance[Index]=Math.Min(Distance[Index],Math.Min(Distance[Diagonal]+3,255)); }
        }
        // ---- 5. 多角形 ----
        public List<NavPolygon>BuildPolygons(){
            var Polygons=new List<NavPolygon>();
            this.PolygonOfSpan=new int[this.SpanY.Length];
            Array.Fill(this.PolygonOfSpan,-1);
            for(var Z=0;Z<this.Depth;Z++){
                for(var X=0;X<this.Width;X++){
                    var Cell=X+Z*this.Width;
                    for(var Index=this.CellStart[Cell];Index<this.CellStart[Cell]+this.CellCount[Cell];Index++){
                        if(this.SpanArea[Index]==NoArea||this.PolygonOfSpan[Index]>=0){ continue; }
                        var Floor=this.SpanY[Index];
                        // まず +R へ、同じ高さの未割り当ての span が続く限り伸ばし、次に +F へ、その幅ぜんぶで続く限り伸ばす。
                        var EndX=X;
                        while(EndX+1<this.Width&&this.FindFree(EndX+1,Z,Floor)>=0){ EndX++; }
                        var EndZ=Z;
                        while(EndZ+1<this.Depth){
                            var All=true;
                            for(var Column=X;Column<=EndX&&All;Column++){ All=this.FindFree(Column,EndZ+1,Floor)>=0; }
                            if(!All){ break; }
                            EndZ++;
                        }
                        var Polygon=Polygons.Count;
                        for(var Row=Z;Row<=EndZ;Row++){
                            for(var Column=X;Column<=EndX;Column++){ this.PolygonOfSpan[this.FindFree(Column,Row,Floor)]=Polygon; }
                        }
                        Polygons.Add(new NavPolygon(X,Z,EndX+1,EndZ+1,Floor));
                    }
                }
            }
            return Polygons;
        }
        private int[]PolygonOfSpan=[];
        /// <summary>そのセルの、高さ<paramref name="Floor"/>の歩ける未割り当ての span。無ければ -1。</summary>
        private int FindFree(int X,int Z,int Floor){
            var Cell=X+Z*this.Width;
            for(var Index=this.CellStart[Cell];Index<this.CellStart[Cell]+this.CellCount[Cell];Index++){
                if(this.SpanY[Index]==Floor&&this.SpanArea[Index]!=NoArea&&this.PolygonOfSpan[Index]<0){ return Index; }
            }
            return -1;
        }
        private int SpanOf(int X,int Z,int Polygon){
            var Cell=X+Z*this.Width;
            for(var Index=this.CellStart[Cell];Index<this.CellStart[Cell]+this.CellCount[Cell];Index++){
                if(this.PolygonOfSpan[Index]==Polygon){ return Index; }
            }
            return -1;
        }
        // ---- 6. 接続 ----
        /// <summary>
        /// 長方形の +R の辺と +F の辺(反対側の辺は隣が数える)を歩き、接続のあるセルの並びのうち同じ隣の多角形に続く区間を portal にする。
        /// </summary>
        public List<NavPortal>BuildPortals(List<NavPolygon>Polygons){
            var Portals=new List<NavPortal>();
            for(var Index=0;Index<Polygons.Count;Index++){
                var Polygon=Polygons[Index];
                var Run=-1;
                var RunStart=0;
                for(var Z=Polygon.MinZ;Z<=Polygon.MaxZ;Z++){
                    var Next=Z<Polygon.MaxZ?this.NeighbourPolygon(Polygon.MaxX-1,Z,Index,2,Polygons,Polygon.MaxX,true):-1;
                    if(Next==Run&&Next>=0){ continue; }
                    if(Run>=0){ Portals.Add(new NavPortal(Index,Run,Polygon.MaxX,RunStart,Polygon.MaxX,Z)); }
                    Run=Next;
                    RunStart=Z;
                }
                Run=-1;
                RunStart=0;
                for(var X=Polygon.MinX;X<=Polygon.MaxX;X++){
                    var Next=X<Polygon.MaxX?this.NeighbourPolygon(X,Polygon.MaxZ-1,Index,1,Polygons,Polygon.MaxZ,false):-1;
                    if(Next==Run&&Next>=0){ continue; }
                    if(Run>=0){ Portals.Add(new NavPortal(Index,Run,RunStart,Polygon.MaxZ,X,Polygon.MaxZ)); }
                    Run=Next;
                    RunStart=X;
                }
            }
            return Portals;
        }
        /// <summary>
        /// 長方形<paramref name="Polygon"/>の端のセル(<paramref name="X"/>,<paramref name="Z"/>)から<paramref name="Direction"/>へ接続した隣の多角形。無い、または隣が境の線から始まらない
        /// 長方形(同じ柱の別の層が重なる特殊な場合)なら -1。
        /// </summary>
        private int NeighbourPolygon(int X,int Z,int Polygon,int Direction,List<NavPolygon>Polygons,int BorderLine,bool Right){
            var Span=this.SpanOf(X,Z,Polygon);
            if(Span<0){ return -1; }
            var Other=this.SpanConnection[Span*4+Direction];
            if(Other<0){ return -1; }
            var Found=this.PolygonOfSpan[Other];
            if(Found<0||Found==Polygon){ return -1; }
            var Rectangle=Polygons[Found];
            return (Right?Rectangle.MinX:Rectangle.MinZ)==BorderLine?Found:-1;
        }
    }
}
