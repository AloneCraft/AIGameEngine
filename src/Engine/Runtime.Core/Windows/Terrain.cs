using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Content.Tiles;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Server;
using AIGameEngine.Rendering.Streaming;
using AIGameEngine.World.Terrain;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 地形（ADR-0100 決定 7、M0134）。Entity の位置が地形の中心（平面は正方形の中心、球は中心）。毎フレーム、カメラの世界の位置からマスの四分木を選び、
/// 新しく要るマスの形を作って描く（1 フレームに作るマスは <see cref="CellsPerFrame"/> まで。まだ無いマスは親のマスを描き続ける）。
/// 高さは <see cref="HeightTiles"/> のタイルの階層（<c>*.cgetiles</c>、球は正距円筒、平面は範囲がメートル）から読む。空なら平ら。
/// </summary>
/// <name ja="地形" en="Landscape" es="Paisaje" zh="地形" ko="랜드스케이프"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,15)]
public struct Terrain(){
    /// <name ja="形状" en="Shape" es="Forma" zh="形状" ko="형태"/>
    public TerrainShape Shape=TerrainShape.Planar;
    /// <summary>平面なら一辺、球なら基準の半径（メートル）。</summary>
    /// <summary xml:lang="en">Side length for a plane, base radius for a sphere (meters).</summary>
    /// <summary xml:lang="es">Longitud del lado si es plano, radio base si es esfera (metros).</summary>
    /// <summary xml:lang="zh">平面时为边长，球体时为基准半径（米）。</summary>
    /// <summary xml:lang="ko">평면이면 한 변의 길이, 구면이면 기준 반지름(미터).</summary>
    /// <name ja="大きさ（m）" en="Size (m)" es="Tamaño (m)" zh="大小（米）" ko="크기(m)"/>
    public float SizeMeters=1000f;
    /// <name ja="マスの分割数" en="Quads per cell" es="Cuadros por celda" zh="单元格网格数" ko="셀당 쿼드 수"/>
    public int GridQuads=16;
    /// <name ja="最大分割段数" en="Maximum depth" es="Profundidad máxima" zh="最大细分层级" ko="최대 분할 깊이"/>
    public int MaximumDepth=10;
    /// <summary>高さの最大の振れ（マスを分けるかの判定の余裕、メートル）。</summary>
    /// <summary xml:lang="en">Maximum height variation (margin for deciding whether to split a cell, meters).</summary>
    /// <summary xml:lang="es">Variación máxima de altura (margen para decidir si dividir una celda, metros).</summary>
    /// <summary xml:lang="zh">高度的最大起伏（判断是否细分单元格时的余量，米）。</summary>
    /// <summary xml:lang="ko">높이의 최대 변화폭(셀을 나눌지 판정할 때의 여유, 미터).</summary>
    /// <name ja="高さの振れ幅（m）" en="Height range (m)" es="Rango de altura (m)" zh="高度范围（米）" ko="높이 범위(m)"/>
    public float HeightRangeMeters=100f;
    /// <summary>頂点の間隔がこの画素より大きいマスを分ける。</summary>
    /// <summary xml:lang="en">Cells whose vertex spacing is larger than this many pixels are split.</summary>
    /// <summary xml:lang="es">Se dividen las celdas cuyo espaciado de vértices supera estos píxeles.</summary>
    /// <summary xml:lang="zh">顶点间距大于该像素数的单元格会被细分。</summary>
    /// <summary xml:lang="ko">정점 간격이 이 픽셀보다 큰 셀을 나눈다.</summary>
    /// <name ja="分割の画素しきい値" en="Pixel threshold" es="Umbral de píxeles" zh="像素阈值" ko="픽셀 임계값"/>
    public float PixelThreshold=8f;
    /// <summary>高さのタイルの階層の索引（空なら平ら）。相対なら実行ファイルのフォルダーから。</summary>
    /// <summary xml:lang="en">Index of the height tile pyramid (flat if empty). A relative path is resolved from the executable folder.</summary>
    /// <summary xml:lang="es">Índice de la pirámide de mosaicos de altura (plano si está vacío). Una ruta relativa se toma desde la carpeta del ejecutable.</summary>
    /// <summary xml:lang="zh">高度瓦片层级的索引（为空则为平面）。相对路径以可执行文件所在文件夹为基准。</summary>
    /// <summary xml:lang="ko">높이 타일 계층의 색인(비어 있으면 평평). 상대 경로는 실행 파일 폴더 기준.</summary>
    /// <name ja="高さタイル" en="Height tiles" es="Mosaicos de altura" zh="高度瓦片" ko="높이 타일"/>
    public string HeightTiles="";
    /// <summary>高さのタイルの段（0 が元の解像度）。</summary>
    /// <summary xml:lang="en">Level of the height tiles (0 is the original resolution).</summary>
    /// <summary xml:lang="es">Nivel de los mosaicos de altura (0 es la resolución original).</summary>
    /// <summary xml:lang="zh">高度瓦片的层级（0 为原始分辨率）。</summary>
    /// <summary xml:lang="ko">높이 타일의 단계(0이 원본 해상도).</summary>
    /// <name ja="高さタイルの段" en="Height tile level" es="Nivel de mosaicos de altura" zh="高度瓦片层级" ko="높이 타일 레벨"/>
    public int HeightLevel=0;
    /// <summary>1 フレームに作るマスの数の上限。</summary>
    /// <summary xml:lang="en">Maximum number of cells built per frame.</summary>
    /// <summary xml:lang="es">Número máximo de celdas creadas por fotograma.</summary>
    /// <summary xml:lang="zh">每帧生成单元格的数量上限。</summary>
    /// <summary xml:lang="ko">한 프레임에 만드는 셀 수의 상한.</summary>
    /// <name ja="毎フレームのマス作成数" en="Cells per frame" es="Celdas por fotograma" zh="每帧生成单元数" ko="프레임당 셀 수"/>
    public int CellsPerFrame=64;
    /// <summary>
    /// 仮想テクスチャ（M0135）: マスごとに色のページを層から作り、1 枚の置き場の画像に並べて貼る。層は下から、<see cref="ColorTiles"/>（色のタイルの階層、空なら灰色）、
    /// 急な所の岩の色。
    /// </summary>
    /// <summary xml:lang="en">Virtual texture: builds a color page per cell from layers and places them in one atlas image. Layers from the bottom: <see cref="ColorTiles"/> (color tile pyramid, gray if empty), then the rock color on steep areas.</summary>
    /// <summary xml:lang="es">Textura virtual: crea por celda una página de color a partir de capas y las coloca en una sola imagen. Capas desde abajo: <see cref="ColorTiles"/> (pirámide de mosaicos de color, gris si está vacío) y el color de roca en las pendientes fuertes.</summary>
    /// <summary xml:lang="zh">虚拟纹理：按单元格用图层生成颜色页，排列在一张图集图像上。图层自下而上为 <see cref="ColorTiles"/>（颜色瓦片层级，为空则为灰色）、陡峭处的岩石颜色。</summary>
    /// <summary xml:lang="ko">가상 텍스처: 셀마다 색 페이지를 레이어로 만들어 한 장의 아틀라스 이미지에 배치한다. 레이어는 아래부터 <see cref="ColorTiles"/>(색 타일 계층, 비어 있으면 회색), 가파른 곳의 암석 색.</summary>
    /// <name ja="仮想テクスチャ" en="Virtual texture" es="Textura virtual" zh="虚拟纹理" ko="가상 텍스처"/>
    public bool VirtualTexture=false;
    /// <summary>色のタイルの階層の索引（RGB、0〜1、sRGB で詰めたもの）。空なら灰色。</summary>
    /// <summary xml:lang="en">Index of the color tile pyramid (RGB, 0 to 1, stored as sRGB). Gray if empty.</summary>
    /// <summary xml:lang="es">Índice de la pirámide de mosaicos de color (RGB, 0 a 1, guardado en sRGB). Gris si está vacío.</summary>
    /// <summary xml:lang="zh">颜色瓦片层级的索引（RGB，0～1，以 sRGB 存储）。为空则为灰色。</summary>
    /// <summary xml:lang="ko">색 타일 계층의 색인(RGB, 0～1, sRGB로 저장). 비어 있으면 회색.</summary>
    /// <name ja="色タイル" en="Color tiles" es="Mosaicos de color" zh="颜色瓦片" ko="색 타일"/>
    public string ColorTiles="";
    /// <name ja="色タイルの段" en="Color tile level" es="Nivel de mosaicos de color" zh="颜色瓦片层级" ko="색 타일 레벨"/>
    public int ColorLevel=0;
    /// <summary>ページの一辺（テクセル、縁を除く）。</summary>
    /// <summary xml:lang="en">Side length of a page (texels, excluding the border).</summary>
    /// <summary xml:lang="es">Lado de una página (téxeles, sin el borde).</summary>
    /// <summary xml:lang="zh">页面的边长（纹素，不含边缘）。</summary>
    /// <summary xml:lang="ko">페이지 한 변의 길이(텍셀, 테두리 제외).</summary>
    /// <name ja="ページの解像度" en="Page size (texels)" es="Tamaño de página (téxeles)" zh="页面大小（纹素）" ko="페이지 크기(텍셀)"/>
    public int PageTexels=64;
}
/// <summary>地形がうまく描けない理由。</summary>
public enum TerrainFailure{None,InvalidSettings,NoCamera,NoTransform,HeightTilesMissing,ColorTilesMissing,NoRenderer}
/// <summary><see cref="Terrain"/> の実行時の状態。</summary>
public struct TerrainRuntime:IRuntimeComponent<Terrain>{
    /// <summary>このフレームに描いたマスの数。</summary>
    public int Cells;
    /// <summary>このフレームに作ったマスの数。</summary>
    public int Built;
    /// <summary>まだ作れていないマスの数（親のマスで代わりに描いた）。</summary>
    public int Pending;
    public int DeepestLevel;
    public TerrainFailure Failure;
}
/// <summary>
/// 地形のマスの置き場（Entity ごと）。描画サーバーのメッシュと物の組（枠）を使い回し、マスが変わったらメッシュの中身を差し替える（GPU を待たない）。
/// </summary>
[EngineService]
public sealed class TerrainStreaming:IDisposable{
    private sealed class State{
        internal TerrainSettings?Settings;
        internal string HeightTiles="";
        internal int HeightLevel;
        internal TilePyramid?Pyramid;
        internal ITerrainHeightField Heights=FlatTerrainHeightField.Instance;
        /// <summary>今の形に使っている筆。</summary>
        internal GroundBrush[]Brushes=[];
        /// <summary>筆が変わり、作り直しを待っているマス。それまでは前の形を描く。</summary>
        internal readonly HashSet<TerrainCell>Stale=[];
        internal int Material=-1;
        internal RenderServer?Renderer;
        internal readonly List<(int Mesh,int Object)>Slots=[];
        internal readonly Stack<int>FreeSlots=new();
        internal readonly Dictionary<TerrainCell,(int Slot,Logical.Vector3 Anchor)>Resident=[];
        internal bool VirtualTexture;
        internal string ColorTiles="";
        internal int ColorLevel;
        internal int PageTexels;
        internal TilePyramid?ColorPyramid;
        internal TerrainVirtualTexture?Pages;
        internal RenderTextureResource?Atlas;
        internal int PagesPerRow;
        /// <summary>このフレームに、地形の Entity から呼ばれた。</summary>
        internal bool Seen;
    }
    /// <summary>仮想テクスチャの置き場の画像の一辺（テクセル）。</summary>
    internal const int AtlasSize=4096;
    private readonly Dictionary<Entity,State>States=[];
    /// <summary>無くなった地形の状態。色の貼り方（材質と置き場の画像）が同じ地形が次に現れたら、使い回す。</summary>
    private readonly List<State>Spare=[];
    /// <summary>無くなった地形のメッシュ。描画サーバーのメッシュは減らせないので、どの地形からも使い回す。</summary>
    private readonly Stack<int>SpareMeshes=new();
    private RenderServer?SpareRenderer;
    internal void Update(Entity Entity,in Terrain Settings,ref TerrainRuntime Runtime,Logical.Vector3 Centre,Logical.Vector3 Camera,ScreenSizeMetric Metric,RenderServer Renderer,GroundBrush[]?Brushes=null){
        if(!this.States.TryGetValue(Entity,out var State)){
            State=this.TakeSpare(in Settings);
            this.States[Entity]=State;
        }
        State.Seen=true;
        if(!ReferenceEquals(this.SpareRenderer,Renderer)){
            this.SpareMeshes.Clear();
            this.SpareRenderer=Renderer;
        }
        if(!ReferenceEquals(State.Renderer,Renderer)){
            // 描画サーバーが替わった（作り直しではなく別の物）。枠は前のサーバーの物なので捨てる。
            State.Slots.Clear();
            State.FreeSlots.Clear();
            State.Resident.Clear();
            State.Material=-1;
            State.Renderer=Renderer;
        }
        var Wanted=new TerrainSettings(Settings.Shape,Centre,LogicalScalar.FromSingle(Settings.SizeMeters),Settings.GridQuads,Settings.MaximumDepth,Settings.HeightRangeMeters,Settings.PixelThreshold);
        if(Wanted.Validate() is not null||!(Settings.SizeMeters>0f)||Settings.CellsPerFrame<=0){
            Runtime.Failure=TerrainFailure.InvalidSettings;
            return;
        }
        if(State.HeightTiles!=Settings.HeightTiles||State.HeightLevel!=Settings.HeightLevel){
            State.Pyramid?.Dispose();
            State.Pyramid=null;
            State.Heights=FlatTerrainHeightField.Instance;
            State.HeightTiles=Settings.HeightTiles;
            State.HeightLevel=Settings.HeightLevel;
            this.Release(State);
            if(Settings.HeightTiles.Length>0){
                var Path=System.IO.Path.IsPathRooted(Settings.HeightTiles)?Settings.HeightTiles:System.IO.Path.Combine(ContentRoot.Directory,Settings.HeightTiles);
                if(!File.Exists(Path)){
                    Runtime.Failure=TerrainFailure.HeightTilesMissing;
                    return;
                }
                State.Pyramid=TilePyramid.Open(Path);
                State.Heights=new TilePyramidHeightField(State.Pyramid,Settings.HeightLevel);
            }
        }
        // 形の設定が変わったら（中心だけの移動は除く）、作ったマスを全部捨てる。
        if(State.Settings is{}Previous&&Previous with{Origin=Centre}!=Wanted){this.Release(State);}
        State.Settings=Wanted;
        this.Paint(State,Wanted,Brushes??[]);
        if(State.VirtualTexture!=Settings.VirtualTexture||State.ColorTiles!=Settings.ColorTiles||State.ColorLevel!=Settings.ColorLevel||State.PageTexels!=Settings.PageTexels){
            // 貼り方が変わった: 材質を作り直し、作ったマスを全部捨てる（枠は残す）。
            State.ColorPyramid?.Dispose();
            State.ColorPyramid=null;
            State.VirtualTexture=Settings.VirtualTexture;
            State.ColorTiles=Settings.ColorTiles;
            State.ColorLevel=Settings.ColorLevel;
            State.PageTexels=Settings.PageTexels;
            State.Material=-1;
            State.Atlas=null;
            this.Release(State);
            if(Settings.VirtualTexture&&Settings.ColorTiles.Length>0){
                var ColorPath=System.IO.Path.IsPathRooted(Settings.ColorTiles)?Settings.ColorTiles:System.IO.Path.Combine(ContentRoot.Directory,Settings.ColorTiles);
                if(!File.Exists(ColorPath)){
                    Runtime.Failure=TerrainFailure.ColorTilesMissing;
                    return;
                }
                State.ColorPyramid=TilePyramid.Open(ColorPath);
            }
        }
        if(State.Settings is{}Current&&State.VirtualTexture){
            List<ITerrainColorLayer>Layers=[];
            if(State.ColorPyramid is{}Colors){Layers.Add(new TileColorLayer(Colors,State.ColorLevel));}
            Layers.Add(new SlopeColorLayer(new Vector3(0.18f,0.17f,0.16f)));
            if(State.Brushes.Length>0){Layers.Add(new BrushColorLayer(State.Brushes,PointScale(Current)));}
            State.Pages=new TerrainVirtualTexture(Current,Shaped(State,Current),Layers,Math.Clamp(State.PageTexels,4,1024));
            State.PagesPerRow=AtlasSize/State.Pages.PageStride;
        }
        if(State.Material<0){
            if(State.VirtualTexture){
                State.Atlas=RenderTextureResource.CreateDynamic(AtlasSize,AtlasSize,RenderTextureColorSpace.Srgb);
                State.Material=Renderer.AddMaterial(new StageMaterialCreateInfo{BaseColorFactor=Vector4.One,RoughnessFactor=0.95f,MetallicFactor=0f,BaseColorTexture=State.Atlas});
            }else{
                State.Material=Renderer.AddMaterial(new StageMaterialCreateInfo{BaseColorFactor=new Vector4(0.62f,0.6f,0.57f,1f),RoughnessFactor=0.95f,MetallicFactor=0f});
            }
            // 材質が替わったので、枠を作り直す（物の材質は後から変えられない）。
            this.ReturnSlots(State);
        }
        var Cells=TerrainCells.Select(Wanted,Camera,Metric);
        // 選ばれなくなったマスの枠を空ける（新しいマスを作れなかった所は、下でそのまま描き続ける）。
        var Built=0;
        var Pending=0;
        var Keep=new HashSet<TerrainCell>();
        var Shape=Shaped(State,Wanted);
        State.Stale.IntersectWith(State.Resident.Keys);
        foreach(var Cell in Cells){
            var Old=State.Resident.TryGetValue(Cell,out var Standing);
            if(Old&&(!State.Stale.Contains(Cell)||Built>=Settings.CellsPerFrame)){Keep.Add(Cell);continue;}
            if(Built>=Settings.CellsPerFrame){
                Pending++;
                // 代わりに、このマスを覆う作ってあるマス（親か子）を残す。
                foreach(var Other in State.Resident.Keys){
                    if(Other.Key.Face==Cell.Key.Face&&(Covers(Other.Key,Cell.Key)||Covers(Cell.Key,Other.Key))){Keep.Add(Other);}
                }
                continue;
            }
            var Mesh=TerrainCellMesh.Build(Wanted,Cell,Shape);
            int Slot;
            var Reused=Old||State.FreeSlots.Count>0;
            if(Old){
                Slot=Standing.Slot;
                State.Stale.Remove(Cell);
            }else if(Reused){
                Slot=State.FreeSlots.Pop();
            }else{
                Slot=State.Slots.Count;
                if(State.VirtualTexture&&Slot>=State.PagesPerRow*State.PagesPerRow){Pending++;continue;}
            }
            var Uvs=Mesh.Uvs;
            if(State.VirtualTexture&&State.Pages is{}Pages&&State.Atlas is{}Atlas){
                // ページは枠の番号の場所に置く。UV は縁の内側を指す。
                var PageX=Slot%State.PagesPerRow*Pages.PageStride;
                var PageY=Slot/State.PagesPerRow*Pages.PageStride;
                Renderer.UpdateTextureRegion(Atlas,PageX,PageY,Pages.PageStride,Pages.PageStride,Pages.ComposePage(Cell.Key));
                Uvs=new Vector2[Mesh.Uvs.Length];
                for(var Index=0;Index<Uvs.Length;Index++){
                    Uvs[Index]=new Vector2(PageX+TerrainVirtualTexture.Border+Mesh.Uvs[Index].X*Pages.PageTexels,PageY+TerrainVirtualTexture.Border+Mesh.Uvs[Index].Y*Pages.PageTexels)/AtlasSize;
                }
            }
            var Info=new StageMeshCreateInfo{Positions=Mesh.Positions,Normals=Mesh.Normals,Tangents=Tangents(Mesh.Normals),Uvs=Uvs,Indices=Mesh.Indices};
            if(Reused){
                Renderer.ReplaceMesh(State.Slots[Slot].Mesh,Info);
            }else{
                if(this.SpareMeshes.TryPop(out var MeshIndex)){Renderer.ReplaceMesh(MeshIndex,Info);}else{MeshIndex=Renderer.AddMesh(Info);}
                var ObjectIndex=Renderer.AddObject(MeshIndex,State.Material);
                if(ObjectIndex<0){this.SpareMeshes.Push(MeshIndex);Runtime.Failure=TerrainFailure.NoRenderer;break;}
                State.Slots.Add((MeshIndex,ObjectIndex));
            }
            State.Resident[Cell]=(Slot,Mesh.Anchor);
            Keep.Add(Cell);
            Built++;
        }
        foreach(var Cell in State.Resident.Keys.Where(Cell=>!Keep.Contains(Cell)).ToArray()){
            var Slot=State.Resident[Cell].Slot;
            State.Resident.Remove(Cell);
            State.FreeSlots.Push(Slot);
        }
        // 置いたマスはカメラから見た位置へ、空いた枠は隠す。
        var Used=new bool[State.Slots.Count];
        foreach(var (Cell,(Slot,Anchor)) in State.Resident){
            Used[Slot]=true;
            (Anchor-Camera).TryToSingle(out var Relative);
            Renderer.SetObjectTransform(State.Slots[Slot].Object,Matrix4x4.CreateTranslation(Relative));
            Renderer.SetObjectVisibility(State.Slots[Slot].Object,true,true);
        }
        for(var Slot=0;Slot<Used.Length;Slot++){
            if(!Used[Slot]){Renderer.SetObjectVisibility(State.Slots[Slot].Object,false,false);}
        }
        Runtime.Cells=State.Resident.Count;
        Runtime.Built=Built;
        Runtime.Pending=Pending;
        Runtime.DeepestLevel=Cells.Count>0?Cells.Max(static Cell=>Cell.Key.Depth):0;
        if(Runtime.Failure!=TerrainFailure.NoRenderer){Runtime.Failure=TerrainFailure.None;}
    }
    private static float PointScale(TerrainSettings Settings)=>Settings.Shape==TerrainShape.Sphere&&Settings.SizeMeters.TryToSingle(out var Radius)?Radius:1f;
    private static ITerrainHeightField Shaped(State State,TerrainSettings Settings)=>State.Brushes.Length==0?State.Heights:new BrushedHeightField(State.Heights,State.Brushes,PointScale(Settings));
    /// <summary>筆が変わったら、前と今の筆のどちらかがかかるマスだけに、作り直しの印を付ける。</summary>
    private void Paint(State State,TerrainSettings Settings,GroundBrush[]Brushes){
        if(ReferenceEquals(State.Brushes,Brushes)||State.Brushes.AsSpan().SequenceEqual(Brushes)){return;}
        var Changed=State.Brushes.Except(Brushes).Concat(Brushes.Except(State.Brushes)).ToArray();
        State.Brushes=Brushes;
        var Scale=PointScale(Settings);
        foreach(var (Cell,(_,Anchor)) in State.Resident){
            if(!(Anchor-Settings.Origin).TryToSingle(out Vector3 Middle)){continue;}
            if(Settings.Shape==TerrainShape.Sphere){Middle=Vector3.Normalize(Middle);}
            // 法線は 1 つ外の点も読むので、マスを包む丸に余裕を持たせる。
            var Reach=TerrainCells.EdgeLengthMeters(Settings,Cell.Key.Depth)*0.95f;
            foreach(var Brush in Changed){
                if((Middle-Brush.Place).Length()*Scale<Reach+Brush.Radius){State.Stale.Add(Cell);break;}
            }
        }
    }
    private State TakeSpare(in Terrain Settings){
        for(var Index=0;Index<this.Spare.Count;Index++){
            var Found=this.Spare[Index];
            if(Found.VirtualTexture!=Settings.VirtualTexture||Found.ColorTiles!=Settings.ColorTiles||Found.ColorLevel!=Settings.ColorLevel||Found.PageTexels!=Settings.PageTexels){continue;}
            this.Spare.RemoveAt(Index);
            return Found;
        }
        return new State();
    }
    /// <summary>地形の描画物を消し、メッシュを使い回しの山へ戻す。</summary>
    private void ReturnSlots(State State){
        foreach(var (Mesh,Object) in State.Slots){
            State.Renderer?.RemoveObject(Object);
            if(ReferenceEquals(State.Renderer,this.SpareRenderer)){this.SpareMeshes.Push(Mesh);}
        }
        State.Slots.Clear();
        State.FreeSlots.Clear();
        State.Resident.Clear();
    }
    /// <summary>このフレームに現れなかった地形（シーンごと片付けた物など）の描画物を消し、残りを次の地形へ回す。</summary>
    internal void ReleaseUnseen(){
        List<Entity>?Gone=null;
        foreach(var (Entity,State) in this.States){
            if(!State.Seen){(Gone??=[]).Add(Entity);}
            State.Seen=false;
        }
        if(Gone is null){return;}
        foreach(var Entity in Gone){
            var State=this.States[Entity];
            this.States.Remove(Entity);
            this.ReturnSlots(State);
            State.Settings=null;
            this.Spare.Add(State);
        }
    }
    /// <summary><paramref name="Coarse"/> が <paramref name="Fine"/> を覆うか（同じ面で、深さが浅いか同じ）。</summary>
    private static bool Covers(TerrainCellKey Coarse,TerrainCellKey Fine){
        if(Coarse.Depth>Fine.Depth){return false;}
        var Shift=Fine.Depth-Coarse.Depth;
        return Fine.X>>Shift==Coarse.X&&Fine.Y>>Shift==Coarse.Y;
    }
    private static Vector4[]Tangents(Vector3[]Normals){
        var Result=new Vector4[Normals.Length];
        for(var Index=0;Index<Normals.Length;Index++){
            var Side=MathF.Abs(Normals[Index].Y)<0.99f?Vector3.UnitY:Vector3.UnitX;
            Result[Index]=new Vector4(Vector3.Normalize(Vector3.Cross(Side,Normals[Index])),1f);
        }
        return Result;
    }
    private void Release(State State){
        foreach(var (Slot,_) in State.Resident.Values){State.FreeSlots.Push(Slot);}
        State.Resident.Clear();
    }
    public void Dispose(){
        foreach(var State in this.States.Values.Concat(this.Spare)){
            State.Pyramid?.Dispose();
            State.ColorPyramid?.Dispose();
        }
        this.States.Clear();
        this.Spare.Clear();
        this.SpareMeshes.Clear();
    }
}
/// <summary>
/// 地形を毎フレーム更新する（カメラの姿勢が決まった後）。カメラと地形の中心は世界の Q64.64 の位置で、描く位置はその差を float にした、カメラから見た位置。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
public struct TerrainUpdate:ISystem{
    public void Update(Entity Entity,ref Terrain Settings,ref TerrainRuntime Runtime,TerrainStreaming Streaming,TerrainGround Ground,EngineHost Host,ref State State){
        if(Host.Renderer is not{}Renderer){
            Runtime.Failure=TerrainFailure.NoRenderer;
            return;
        }
        var Camera=Host.RenderCamera;
        var Height=Renderer.SurfaceHeight;
        if(!Host.TryGetCameraPose(out var Pose,out _)||!Camera.TryGetScreenSizeMetric(Height,out var Metric)){
            Runtime.Failure=TerrainFailure.NoCamera;
            return;
        }
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success){
            Runtime.Failure=TerrainFailure.NoTransform;
            return;
        }
        var Centre=new Logical.Vector3(World.M41,World.M42,World.M43);
        var CameraPosition=new Logical.Vector3(Pose.M41,Pose.M42,Pose.M43);
        Streaming.Update(Entity,in Settings,ref Runtime,Centre,CameraPosition,Metric,Renderer,Ground.Find(Entity)?.Brushes);
    }
}
/// <summary>無くなった地形を片付ける。地形が 1 つも無いフレームでも動く。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(TerrainUpdate))]
public struct TerrainRelease:ISystem{
    public void Update(ref AppHostRuntime Runtime,TerrainStreaming Streaming)=>Streaming.ReleaseUnseen();
}
