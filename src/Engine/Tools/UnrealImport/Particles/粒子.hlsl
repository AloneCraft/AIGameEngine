// UE の粒子の計算（Niagara）を GPU で動かすための土台。tools/UnrealImport が、放出元ごとの計算（.cgecompute）から読み込む。
// 並びと決まりは、ゲーム側の「粒の計算機.cs」と合わせる。
struct NiagaraRandInfo{ int Seed1;int Seed2;int Seed3; };
struct NiagaraID{ int Index;int AcquireTag; };
struct NiagaraEmitterID{ int ID; };
struct NiagaraSpawnInfo{ int Count;float InterpStartDt;float IntervalDt;int SpawnGroup; };
struct MeshTriCoordinate{ int Tri;float3 BaryCoord; };
struct FViewTile{ float3 PreViewTranslation;float3 WorldCameraOrigin;float3 WorldViewOrigin; };
struct FViewInfo{ FViewTile TileOffset;float4x4 TranslatedWorldToClip;float4x4 WorldToClip;float3 WorldCameraOrigin;float3 WorldViewOrigin;float4 ScreenPositionScaleBias;float3 ViewForward;float3 ViewUp;float3 ViewRight;float4 ViewSizeAndInvSize;float4 BufferSizeAndInvSize;float NearPlane; };
// ---- 見出し（定数の 0～7 行）
#define READ_PARTICLES Constants[0].x
#define WRITE_PARTICLES Constants[0].y
#define CAPACITY Constants[0].z
#define COUNTS Constants[0].w
#define SPAWN_COUNT Constants[2].x
#define ID_TABLE Constants[3].z
#define FREE_IDS Constants[3].w
#define ID_CAPACITY Constants[4].x
#define SPAWNED Constants[4].y
#define SPAWN_MODE Constants[4].z
#define SPAWN_BEFORE Constants[4].w
#define EXTENT Constants[5].xyz
// 数の置き場（COUNTS から）：0 今の数、1 書いている数、2 空き札の数
// ---- 粒ごとに変わる値
static int3 GDispatchThreadId;
static int GLinearThreadId;
static int3 GGroupId;
static int3 GGroupThreadId;
static int GGroupIndex;
static int C_ExecIndex=0;
static int C_ExecutionCount=0;
static int C_SpawnGroup=0;
static int C_InterpSpawn_Index=0;
static bool C_Alive=true;
static float C_DeltaTime=0,C_InverseDeltaTime=0,C_SpawnInterval=0,C_InterpSpawnStartDt=0,C_SpawnInterp=1;
static float C_InterpSpawn_SpawnTime=0,C_InterpSpawn_UpdateTime=0,C_InterpSpawn_InvSpawnTime=0,C_InterpSpawn_InvUpdateTime=0;
static int RandomCounterDeterministic=0;
static int RandomTurn=-1;
static int RandomIndex=0;
void Begin(int Exec,int Whole,int Count){
    C_ExecIndex=Exec;
    RandomIndex=Whole;
    C_ExecutionCount=Count;
    C_Alive=true;
    C_DeltaTime=asfloat(Constants[3].x);
    C_InverseDeltaTime=asfloat(Constants[3].y);
    RandomCounterDeterministic=0;
    RandomTurn=-1;
}
/// 升を回る計算の始め。升の外なら false。
bool BeginCells(uint3 Id,uint3 Group,uint3 InGroup,bool Flat){
    if(any(Id>=EXTENT)){ return false; }
    GDispatchThreadId=(int3)Id;
    GLinearThreadId=(int)(Id.x+EXTENT.x*(Id.y+EXTENT.y*Id.z));
    GGroupId=(int3)Group;
    GGroupThreadId=(int3)InGroup;
    Begin(GLinearThreadId,GLinearThreadId,(int)(EXTENT.x*EXTENT.y*EXTENT.z));
    return true;
}
bool BeginParticle(uint Id){
    int Count=Storage[COUNTS];
    if((int)Id>=Count){ return false; }
    GDispatchThreadId=int3((int)Id,0,0);
    GLinearThreadId=(int)Id;
    Begin((int)Id,(int)Id,Count);
    return true;
}
bool BeginSpawn(uint Id){
    if(Id>=SPAWN_COUNT){ return false; }
    GDispatchThreadId=int3((int)Id,0,0);
    GLinearThreadId=(int)Id;
    Begin((int)Id,(int)(SPAWNED+Id),(int)SPAWN_COUNT);
    C_InterpSpawnStartDt=asfloat(Constants[2].y);
    C_SpawnInterval=asfloat(Constants[2].z);
    C_SpawnGroup=(int)Constants[2].w;
    C_InterpSpawn_Index=(int)Id;
    C_InterpSpawn_SpawnTime=C_InterpSpawnStartDt+C_SpawnInterval*Id;
    C_InterpSpawn_UpdateTime=C_DeltaTime-C_InterpSpawn_SpawnTime;
    C_InterpSpawn_InvSpawnTime=1.0/C_InterpSpawn_SpawnTime;
    C_InterpSpawn_InvUpdateTime=1.0/C_InterpSpawn_UpdateTime;
    C_SpawnInterp=C_InterpSpawn_SpawnTime*C_InverseDeltaTime;
    return true;
}
NiagaraID MakeNiagaraID(int Index,int AcquireTag){ NiagaraID Result={ Index,AcquireTag }; return Result; }
/// 新しい粒の札。空き札の並びの後ろから取る。
NiagaraID TakeID(uint Id){
    NiagaraID Result;
    int At=Storage[COUNTS+2]-1-(int)(SPAWN_BEFORE+Id);
    Result.Index=-1;
    Result.AcquireTag=(int)Constants[1].z;
    if(At>=0){ Result.Index=Storage[FREE_IDS+At]; } else { C_Alive=false; }
    return Result;
}
// ---- 定数の読み方
float4x4 ReadMatrix(int Row){ return float4x4(asfloat(Constants[Row]),asfloat(Constants[Row+1]),asfloat(Constants[Row+2]),asfloat(Constants[Row+3])); }
NiagaraID ReadNiagaraID(int Row){ NiagaraID Result={ asint(Constants[Row].x),asint(Constants[Row].y) }; return Result; }
NiagaraEmitterID ReadNiagaraEmitterID(int Row){ NiagaraEmitterID Result={ asint(Constants[Row].x) }; return Result; }
NiagaraSpawnInfo ReadNiagaraSpawnInfo(int Row){ NiagaraSpawnInfo Result={ asint(Constants[Row].x),asfloat(Constants[Row].y),asfloat(Constants[Row].z),asint(Constants[Row].w) }; return Result; }
FViewInfo ReadView(int Row){
    FViewInfo Result;
    Result.TranslatedWorldToClip=ReadMatrix(Row);
    Result.WorldToClip=ReadMatrix(Row+4);
    float4 Eye=asfloat(Constants[Row+8]);
    Result.WorldCameraOrigin=Eye.xyz;
    Result.WorldViewOrigin=Eye.xyz;
    Result.NearPlane=Eye.w;
    Result.TileOffset.PreViewTranslation=-Eye.xyz;
    Result.TileOffset.WorldCameraOrigin=Eye.xyz;
    Result.TileOffset.WorldViewOrigin=Eye.xyz;
    Result.ViewForward=asfloat(Constants[Row+9].xyz);
    Result.ViewUp=asfloat(Constants[Row+10].xyz);
    Result.ViewRight=asfloat(Constants[Row+11].xyz);
    Result.ScreenPositionScaleBias=asfloat(Constants[Row+12]);
    Result.ViewSizeAndInvSize=asfloat(Constants[Row+13]);
    Result.BufferSizeAndInvSize=asfloat(Constants[Row+14]);
    return Result;
}
// ---- UE の土台の関数
int ExecIndex(){ return C_ExecIndex; }
float GetSpawnInterpolation(){ return C_SpawnInterp; }
int SimulationStage_GetIterationIndex(){ return (int)Constants[1].x; }
int SimulationStage_GetNumIterations(){ return (int)Constants[1].y; }
float SimulationStage_GetNormalizedIterationIndex(){ return (float)Constants[1].x/max((float)Constants[1].y-1,1); }
int SimulationStage_GetLoopIndex(){ return 0; }
int SimulationStage_GetNumLoops(){ return 1; }
float SimulationStage_GetNormalizedLoopIndex(){ return 0; }
float Reciprocal(float Value){ return 1.0/Value; }
float2 Reciprocal(float2 Value){ return 1.0/Value; }
float3 Reciprocal(float3 Value){ return 1.0/Value; }
float4 Reciprocal(float4 Value){ return 1.0/Value; }
float Modulo(float A,float B){ return fmod(A,B); }
float2 Modulo(float2 A,float2 B){ return fmod(A,B); }
float3 Modulo(float3 A,float3 B){ return fmod(A,B); }
float4 Modulo(float4 A,float4 B){ return fmod(A,B); }
int Modulo(int A,int B){ return B==0?0:A%B; }
float ModuloPrecise(float A,float B){ return A-B*trunc(A/B); }
float2 ModuloPrecise(float2 A,float2 B){ return A-B*trunc(A/B); }
float3 ModuloPrecise(float3 A,float3 B){ return A-B*trunc(A/B); }
float4 ModuloPrecise(float4 A,float4 B){ return A-B*trunc(A/B); }
int ModuloPrecise(int A,int B){ return B==0?0:A%B; }
float PositiveClampedPow(float A,float B){ return A<=0?0:pow(A,B); }
float2 PositiveClampedPow(float2 A,float2 B){ return float2(PositiveClampedPow(A.x,B.x),PositiveClampedPow(A.y,B.y)); }
float3 PositiveClampedPow(float3 A,float3 B){ return float3(PositiveClampedPow(A.xy,B.xy),PositiveClampedPow(A.z,B.z)); }
float4 PositiveClampedPow(float4 A,float4 B){ return float4(PositiveClampedPow(A.xy,B.xy),PositiveClampedPow(A.zw,B.zw)); }
bool NiagaraAll(bool Value){ return Value; }
bool NiagaraAll(bool2 Value){ return all(Value); }
bool NiagaraAll(bool3 Value){ return all(Value); }
bool NiagaraAll(bool4 Value){ return all(Value); }
bool NiagaraAny(bool Value){ return Value; }
bool NiagaraAny(bool2 Value){ return any(Value); }
bool NiagaraAny(bool3 Value){ return any(Value); }
bool NiagaraAny(bool4 Value){ return any(Value); }
float4 NiagaraGPU_QuatMul(float4 A,float4 B){ return float4(A.w*B.xyz+B.w*A.xyz+cross(A.xyz,B.xyz),A.w*B.w-dot(A.xyz,B.xyz)); }
float4 NiagaraQuatSLerp(float4 A,float4 B,float Rate){
    float Raw=dot(A,B);
    float Near=abs(Raw);
    float First=1-Rate,Second=Rate;
    if(Near<0.9999){
        float Angle=acos(Near);
        float Inverse=1/sin(Angle);
        First=sin((1-Rate)*Angle)*Inverse;
        Second=sin(Rate*Angle)*Inverse;
    }
    if(Raw<0){ Second=-Second; }
    return First*A+Second*B;
}
void FastMatrixToQuaternion(float4x4 M,out float4 Quat){
    float Trace=M[0][0]+M[1][1]+M[2][2];
    if(Trace>0){
        float Root=sqrt(Trace+1);
        float Half=0.5/Root;
        Quat=float4((M[1][2]-M[2][1])*Half,(M[2][0]-M[0][2])*Half,(M[0][1]-M[1][0])*Half,0.5*Root);
    } else if(M[0][0]>M[1][1]&&M[0][0]>M[2][2]){
        float Root=sqrt(M[0][0]-M[1][1]-M[2][2]+1);
        float Half=0.5/Root;
        Quat=float4(0.5*Root,(M[0][1]+M[1][0])*Half,(M[0][2]+M[2][0])*Half,(M[1][2]-M[2][1])*Half);
    } else if(M[1][1]>M[2][2]){
        float Root=sqrt(M[1][1]-M[2][2]-M[0][0]+1);
        float Half=0.5/Root;
        Quat=float4((M[1][0]+M[0][1])*Half,0.5*Root,(M[1][2]+M[2][1])*Half,(M[2][0]-M[0][2])*Half);
    } else {
        float Root=sqrt(M[2][2]-M[0][0]-M[1][1]+1);
        float Half=0.5/Root;
        Quat=float4((M[2][0]+M[0][2])*Half,(M[2][1]+M[1][2])*Half,0.5*Root,(M[0][1]-M[1][0])*Half);
    }
}
// ---- 乱数
float4 rand4(int A,int B,int C,int D){
    int4 V=int4(D,A,B,C)*1664525+1013904223;
    for(int Turn=0;Turn<2;Turn++){
        V.x+=V.y*V.w;
        V.y+=V.z*V.x;
        V.z+=V.x*V.y;
        V.w+=V.y*V.z;
    }
    return float4((V>>8)&0x00ffffff)/16777216.0;
}
float3 rand3(int A,int B,int C,int D){
    int3 V=int3(A,B,D|(C<<16))*1664525+1013904223;
    for(int Turn=0;Turn<2;Turn++){
        V.x+=V.y*V.z;
        V.y+=V.z*V.x;
        V.z+=V.x*V.y;
    }
    return float3((V>>8)&0x00ffffff)/16777216.0;
}
float4 NextRandom(){ RandomTurn--; return rand4(RandomIndex,(int)Constants[1].z,RandomIndex,RandomTurn); }
float3 SeededRandom(int A,int B,int C){ RandomCounterDeterministic++; return rand3(A,B,C,RandomCounterDeterministic); }
float rand(float Value){ return NextRandom().x*Value; }
float2 rand(float2 Value){ return NextRandom().xy*Value; }
float3 rand(float3 Value){ return NextRandom().xyz*Value; }
float4 rand(float4 Value){ return NextRandom()*Value; }
int rand(int Value){ return (int)(NextRandom().x*(Value+1)); }
float rand(float Value,int A,int B,int C){ return SeededRandom(A,B,C).x*Value; }
float2 rand(float2 Value,int A,int B,int C){ return SeededRandom(A,B,C).xy*Value; }
float3 rand(float3 Value,int A,int B,int C){ return SeededRandom(A,B,C)*Value; }
float4 rand(float4 Value,int A,int B,int C){ RandomCounterDeterministic++; return rand4(A,B,C,RandomCounterDeterministic)*Value; }
int rand(int Value,int A,int B,int C){ return (int)(SeededRandom(A,B,C).x*(Value+1)); }
float rand_float(float Value){ return rand(Value); }
float2 rand_float(float2 Value){ return rand(Value); }
float3 rand_float(float3 Value){ return rand(Value); }
float4 rand_float(float4 Value){ return rand(Value); }
float rand_float(float Value,int A,int B,int C){ return rand(Value,A,B,C); }
float2 rand_float(float2 Value,int A,int B,int C){ return rand(Value,A,B,C); }
float3 rand_float(float3 Value,int A,int B,int C){ return rand(Value,A,B,C); }
float4 rand_float(float4 Value,int A,int B,int C){ return rand(Value,A,B,C); }
int rand_int(int Value){ return (int)(NextRandom().x*Value); }
int rand_int(int Value,int A,int B,int C){ return rand(Value-1,A,B,C); }
int hash_single(int A){
    int X=(A^61)^(A>>16);
    X+=X<<3;
    X^=X>>4;
    X*=0x27d4eb2d;
    X^=X>>15;
    return X;
}
int hash(int A,int B){ return hash_single(A)^hash_single(B*31); }
float hash_float(int A,int B){ return (hash(A,B)&0x00ffffff)/16777216.0; }
// ---- なめらかな乱れ
uint3 MixCorner(int3 At){
    uint3 V=(uint3)At*1664525u+1013904223u;
    V.x+=V.y*V.z;
    V.y+=V.z*V.x;
    V.z+=V.x*V.y;
    V.x+=V.y*V.z;
    V.y+=V.z*V.x;
    V.z+=V.x*V.y;
    return V>>16;
}
float3 CornerSlope(uint Drawn){ return float3((Drawn&0x8000)/16384.0,(Drawn&0x4000)/8192.0,(Drawn&0x2000)/4096.0)-1; }
float3 SwirlAt(float3 At){
    float3 Corner=floor(At+dot(At,1)/3);
    float3 Base=Corner-dot(Corner,1)/6;
    float3 Rest=At-Base;
    float3 A=step(Rest.yzx,Rest);
    float3 B=1-A.zxy;
    float3 Corners[4]={ Base,Base+min(A,B)-1.0/6,Base+max(A,B)-1.0/3,Base+0.5 };
    float3 SumX=0,SumY=0,SumZ=0;
    for(int Index=0;Index<4;Index++){
        float3 Gap=At-Corners[Index];
        uint3 Drawn=MixCorner((int3)floor(6*Corners[Index]+0.5));
        float3 X=CornerSlope(Drawn.x),Y=CornerSlope(Drawn.y),Z=CornerSlope(Drawn.z);
        const float Scale=1024.0/375;
        float Near=clamp(dot(Gap,Gap)*2,0,1);
        float Value=Scale*(1+Near*(-3+Near*(3-Near)));
        float Change=Scale*(-12+Near*(24-Near*12));
        SumX+=Value*X+Change*dot(X,Gap)*Gap;
        SumY+=Value*Y+Change*dot(Y,Gap)*Gap;
        SumZ+=Value*Z+Change*dot(Z,Gap)*Gap;
    }
    return float3(SumY.z-SumZ.y,SumZ.x-SumX.z,SumX.y-SumY.x);
}
float3 PerlinCorner(int3 At){
    uint Drawn=MixCorner(At).x%12;
    float A=(Drawn&1)*2.0-1,B=(float)(Drawn&2)-1;
    return Drawn/4==0?float3(A,B,0):Drawn/4==1?float3(A,0,B):float3(0,A,B);
}
float FastGradientPerlinNoise3D_TEX(float3 At){
    At-=floor(At/15)*15;
    int3 Cell=(int3)At;
    float3 Rest=At-Cell;
    float3 Rate=Rest*Rest*Rest*(Rest*(Rest*6-15)+10);
    float Sum=0;
    for(int Index=0;Index<8;Index++){
        int3 Side=int3(Index&1,(Index>>1)&1,Index>>2);
        float3 Weight=Side+(1-2*Side)*(1-Rate);
        Sum+=Weight.x*Weight.y*Weight.z*dot(PerlinCorner((Cell+Side)%15),Rest-Side);
    }
    return Sum;
}
// ---- 高速フーリエ変換の部品
float2 ComplexCon(float2 Z){ return float2(Z.x,-Z.y); }
float2 ComplexMultEqs(float2 A,float2 B){ return float2(A.x*B.x-A.y*B.y,A.x*B.y+A.y*B.x); }
float EigenValue(int X,int Y,int SizeX,int SizeY,float Pi,float Step){
    float A=sin(Pi*X/(2.0*SizeX))/Step,B=sin(Pi*Y/(2.0*SizeY))/Step;
    return -4*(A*A+B*B);
}
// ---- 格子。札は 1 行目＝読む面・書く面・値の数・そのほか、2 行目＝升の数と合計
int CellAt(int Door,int3 Cell){
    uint3 Size=Constants[Door+1].xyz;
    if(any((uint3)Cell>=Size)){ return -1; }
    return Cell.x+(int)Size.x*(Cell.y+(int)Size.y*Cell.z);
}
int3 CellSize(int Door){ return (int3)Constants[Door+1].xyz; }
int3 CellNow(int Door,int Ways){
    int3 Size=CellSize(Door);
    if((int)Constants[1].w==Ways){ return GDispatchThreadId; }
    return int3(GLinearThreadId%Size.x,GLinearThreadId/Size.x%Size.y,GLinearThreadId/(Size.x*Size.y));
}
float GridGet(int Door,int Value,int At){
    if((uint)Value>=Constants[Door].z||At<0){ return 0; }
    return asfloat(Storage[Constants[Door].x+Value*Constants[Door+1].w+At]);
}
float GridGetWritten(int Door,int Value,int At){
    if((uint)Value>=Constants[Door].z||At<0){ return 0; }
    return asfloat(Storage[Constants[Door].y+Value*Constants[Door+1].w+At]);
}
void GridSet(int Door,int Value,int At,float To){
    if((uint)Value<Constants[Door].z&&At>=0){ Storage[Constants[Door].y+Value*Constants[Door+1].w+At]=asint(To); }
}
void GridCopy(int Door,int At){
    if(At<0){ return; }
    for(uint Value=0;Value<Constants[Door].z;Value++){ Storage[Constants[Door].y+Value*Constants[Door+1].w+At]=Storage[Constants[Door].x+Value*Constants[Door+1].w+At]; }
}
float GridMix(int Door,int Value,float3 Unit){
    if((uint)Value>=Constants[Door].z){ return 0; }
    uint Start=Constants[Door].x+Value*Constants[Door+1].w;
    int3 Size=CellSize(Door);
    float3 At=clamp(Unit*Size-0.5,0,Size-1);
    int3 A=(int3)At;
    int3 B=min(A+1,Size-1);
    float3 Rate=At-A;
    float Result=0;
    [loop]for(int Layer=0;Layer<(Size.z==1?1:2);Layer++){
        uint Row=Start+(Layer==0?A.z:B.z)*Size.x*Size.y;
        float Low=lerp(asfloat(Storage[Row+A.y*Size.x+A.x]),asfloat(Storage[Row+A.y*Size.x+B.x]),Rate.x);
        float High=lerp(asfloat(Storage[Row+B.y*Size.x+A.x]),asfloat(Storage[Row+B.y*Size.x+B.x]),Rate.x);
        float Flat=lerp(Low,High,Rate.y);
        Result=Layer==0?Flat:lerp(Result,Flat,Rate.z);
    }
    return Result;
}
float CubicLine(float A,float B,float C,float D,float Rate){
    float One=-11*A+18*B-9*C+2*D;
    float Two=6*A-15*B+12*C-3*D;
    float Three=-A+3*B-3*C+D;
    float At=1+Rate;
    return (6*A+At*(One+At*(Two+At*Three)))/6;
}
float GridSmooth(int Door,int Value,float3 Unit,bool Flat){
    if((uint)Value>=Constants[Door].z){ return 0; }
    int3 Size=CellSize(Door);
    float3 At=Unit*Size-0.5;
    int3 Cell=(int3)floor(At);
    if(Flat){
        if(any(Cell.xy<2)||any(Cell.xy>=Size.xy-3)){ return GridMix(Door,Value,float3(Unit.xy,0)); }
        Cell.z=0;
    } else if(any(Cell<=1)||any(Cell>=Size-2)){ return GridMix(Door,Value,Unit); }
    uint Start=Constants[Door].x+Value*Constants[Door+1].w;
    float Low=3.4e38,High=-3.4e38;
    float Deep[4]={ 0,0,0,0 };
    [loop]for(int Layer=0;Layer<(Flat?1:4);Layer++){
        uint Row=Start+(Flat?0:Cell.z+Layer-1)*Size.x*Size.y;
        float Tall[4];
        [loop]for(int Line=0;Line<4;Line++){
            uint Head=Row+(Cell.y+Line-1)*Size.x+Cell.x-1;
            float4 V=asfloat(int4(Storage[Head],Storage[Head+1],Storage[Head+2],Storage[Head+3]));
            Low=min(Low,min(min(V.x,V.y),min(V.z,V.w)));
            High=max(High,max(max(V.x,V.y),max(V.z,V.w)));
            Tall[Line]=CubicLine(V.x,V.y,V.z,V.w,At.x-Cell.x);
        }
        Deep[Layer]=CubicLine(Tall[0],Tall[1],Tall[2],Tall[3],At.y-Cell.y);
    }
    if(Flat){ return Deep[0]<Low||Deep[0]>High?GridMix(Door,Value,float3(Unit.xy,0)):Deep[0]; }
    return clamp(CubicLine(Deep[0],Deep[1],Deep[2],Deep[3],At.z-Cell.z),Low,High);
}
float2 GridGet2(int Door,int Value,int At){ return float2(GridGet(Door,Value,At),GridGet(Door,Value+1,At)); }
float3 GridGet3(int Door,int Value,int At){ return float3(GridGet2(Door,Value,At),GridGet(Door,Value+2,At)); }
float4 GridGet4(int Door,int Value,int At){ return float4(GridGet2(Door,Value,At),GridGet2(Door,Value+2,At)); }
void GridSet(int Door,int Value,int At,float2 To){ GridSet(Door,Value,At,To.x); GridSet(Door,Value+1,At,To.y); }
void GridSet(int Door,int Value,int At,float3 To){ GridSet(Door,Value,At,To.xy); GridSet(Door,Value+2,At,To.z); }
void GridSet(int Door,int Value,int At,float4 To){ GridSet(Door,Value,At,To.xy); GridSet(Door,Value+2,At,To.zw); }
float2 GridMix2(int Door,int Value,float3 Unit){ return float2(GridMix(Door,Value,Unit),GridMix(Door,Value+1,Unit)); }
float3 GridMix3(int Door,int Value,float3 Unit){ return float3(GridMix2(Door,Value,Unit),GridMix(Door,Value+2,Unit)); }
float4 GridMix4(int Door,int Value,float3 Unit){ return float4(GridMix2(Door,Value,Unit),GridMix2(Door,Value+2,Unit)); }
// ---- 平らな格子
void Grid2DCollection_GetNumCells(int Door,out int X,out int Y){ X=CellSize(Door).x; Y=CellSize(Door).y; }
void Grid2DCollection_UnitToIndex(int Door,float2 Unit,out int X,out int Y){ int2 At=(int2)round(Unit*CellSize(Door).xy-0.5); X=At.x; Y=At.y; }
void Grid2DCollection_UnitToFloatIndex(int Door,float2 Unit,out float2 At){ At=Unit*CellSize(Door).xy-0.5; }
void Grid2DCollection_IndexToUnit(int Door,float X,float Y,out float3 Unit){ Unit=float3((float2(X,Y)+0.5)/CellSize(Door).xy,0); }
void Grid2DCollection_IndexToLinear(int Door,int X,int Y,out int At){ At=X+Y*CellSize(Door).x; }
void Grid2DCollection_LinearToIndex(int Door,int At,out int X,out int Y){ X=At%CellSize(Door).x; Y=At/CellSize(Door).x; }
void Grid2DCollection_ExecutionIndexToGridIndex(int Door,out int X,out int Y){ int3 At=CellNow(Door,2); X=At.x; Y=At.y; }
void Grid2DCollection_ExecutionIndexToUnit(int Door,out float2 Unit){ Unit=(CellNow(Door,2).xy+0.5)/CellSize(Door).xy; }
void Grid2DCollection_UnitToSimulation(int Door,float3 Unit,float4x4 Place,out float3 At){ At=mul(float4(Unit,1),Place).xyz; }
void Grid2DCollection_SimulationToUnit(int Door,float3 At,float4x4 Place,out float3 Unit){ Unit=mul(float4(At,1),Place).xyz; }
void Grid2DCollection_CopyPreviousToCurrentForCell(int Door,int X,int Y){ GridCopy(Door,CellAt(Door,int3(X,Y,0))); }
void Grid2DCollection_GetGridValue(int Door,int X,int Y,int Value,out float Result){ Result=GridGet(Door,Value,CellAt(Door,int3(X,Y,0))); }
void Grid2DCollection_GetPreviousValueAtIndex(int Door,int X,int Y,int Value,out float Result){ Result=GridGet(Door,Value,CellAt(Door,int3(X,Y,0))); }
void Grid2DCollection_SetGridValue(int Door,int X,int Y,int Value,float To,out int Ignored){ Ignored=0; GridSet(Door,Value,CellAt(Door,int3(X,Y,0)),To); }
void Grid2DCollection_SetValueAtIndex(int Door,int X,int Y,int Value,float To){ GridSet(Door,Value,CellAt(Door,int3(X,Y,0)),To); }
void Grid2DCollection_SampleGrid(int Door,float X,float Y,int Value,out float Result){ Result=GridMix(Door,Value,float3(X,Y,0)); }
void Grid2DCollection_SamplePreviousGridAtIndex(int Door,float X,float Y,int Value,out float Result){ Result=GridMix(Door,Value,float3(X,Y,0)); }
void Grid2DCollection_CubicSamplePreviousGridAtIndex(int Door,float X,float Y,int Value,out float Result){ Result=GridSmooth(Door,Value,float3(X,Y,0),true); }
void Grid2DCollection_GetFloatAttributeIndex(int Door,int Word,out int Value){ Value=Word; }
void Grid2DCollection_GetVector2DAttributeIndex(int Door,int Word,out int Value){ Value=Word; }
void Grid2DCollection_GetVectorAttributeIndex(int Door,int Word,out int Value){ Value=Word; }
void Grid2DCollection_GetVector4AttributeIndex(int Door,int Word,out int Value){ Value=Word; }
void Grid2DCollection_GetPreviousFloatValue(int Door,int Word,int X,int Y,out float Result){ Result=GridGet(Door,Word,CellAt(Door,int3(X,Y,0))); }
void Grid2DCollection_GetFloatValue(int Door,int Word,int X,int Y,out float Result){ Result=GridGet(Door,Word,CellAt(Door,int3(X,Y,0))); }
void Grid2DCollection_GetPreviousVector2DValue(int Door,int Word,int X,int Y,out float2 Result){ Result=GridGet2(Door,Word,CellAt(Door,int3(X,Y,0))); }
void Grid2DCollection_GetVector2Value(int Door,int Word,int X,int Y,out float2 Result){ Result=GridGet2(Door,Word,CellAt(Door,int3(X,Y,0))); }
void Grid2DCollection_GetPreviousVector4Value(int Door,int Word,int X,int Y,out float4 Result){ Result=GridGet4(Door,Word,CellAt(Door,int3(X,Y,0))); }
void Grid2DCollection_SetFloatValue(int Door,int Word,int X,int Y,float To){ GridSet(Door,Word,CellAt(Door,int3(X,Y,0)),To); }
void Grid2DCollection_SetVector2DValue(int Door,int Word,int X,int Y,float2 To){ GridSet(Door,Word,CellAt(Door,int3(X,Y,0)),To); }
void Grid2DCollection_SetVector2Value(int Door,int Word,int X,int Y,float2 To){ GridSet(Door,Word,CellAt(Door,int3(X,Y,0)),To); }
void Grid2DCollection_SetVector4Value(int Door,int Word,int X,int Y,float4 To){ GridSet(Door,Word,CellAt(Door,int3(X,Y,0)),To); }
void Grid2DCollection_SamplePreviousGridFloatValue(int Door,int Word,float2 Unit,out float Result){ Result=GridMix(Door,Word,float3(Unit,0)); }
void Grid2DCollection_CubicSamplePreviousGridFloatValue(int Door,int Word,float2 Unit,out float Result){ Result=GridSmooth(Door,Word,float3(Unit,0),true); }
void Grid2DCollection_SamplePreviousGridVector2DValue(int Door,int Word,float2 Unit,out float2 Result){ Result=GridMix2(Door,Word,float3(Unit,0)); }
void Grid2DCollection_SampleGridVector2Value(int Door,int Word,float2 Unit,out float2 Result){ Result=GridMix2(Door,Word,float3(Unit,0)); }
void Grid2DCollection_CubicSamplePreviousGridVector2DValue(int Door,int Word,float2 Unit,out float2 Result){ Result=float2(GridSmooth(Door,Word,float3(Unit,0),true),GridSmooth(Door,Word+1,float3(Unit,0),true)); }
void Grid2DCollection_SampleGridVector4Value(int Door,int Word,float2 Unit,out float4 Result){ Result=GridMix4(Door,Word,float3(Unit,0)); }
// ---- 立体の格子
#define SOLID_CELLS(Kind) \
void Kind##_GetNumCells(int Door,out int X,out int Y,out int Z){ int3 Size=CellSize(Door); X=Size.x; Y=Size.y; Z=Size.z; } \
void Kind##_UnitToIndex(int Door,float3 Unit,out int X,out int Y,out int Z){ int3 At=(int3)round(Unit*CellSize(Door)-0.5); X=At.x; Y=At.y; Z=At.z; } \
void Kind##_UnitToFloatIndex(int Door,float3 Unit,out float3 At){ At=Unit*CellSize(Door)-0.5; } \
void Kind##_IndexToUnit(int Door,float X,float Y,float Z,out float3 Unit){ Unit=(float3(X,Y,Z)+0.5)/CellSize(Door); } \
void Kind##_IndexToLinear(int Door,int X,int Y,int Z,out int At){ int3 Size=CellSize(Door); At=X+Size.x*(Y+Size.y*Z); } \
void Kind##_LinearToIndex(int Door,int At,out int X,out int Y,out int Z){ int3 Size=CellSize(Door); X=At%Size.x; Y=At/Size.x%Size.y; Z=At/(Size.x*Size.y); } \
void Kind##_ExecutionIndexToGridIndex(int Door,out int X,out int Y,out int Z){ int3 At=CellNow(Door,3); X=At.x; Y=At.y; Z=At.z; } \
void Kind##_ExecutionIndexToUnit(int Door,out float3 Unit){ Unit=(CellNow(Door,3)+0.5)/CellSize(Door); } \
void Kind##_UnitToSimulation(int Door,float3 Unit,float4x4 Place,out float3 At){ At=mul(float4(Unit,1),Place).xyz; } \
void Kind##_SimulationToUnit(int Door,float3 At,float4x4 Place,out float3 Unit){ Unit=mul(float4(At,1),Place).xyz; }
#define SOLID_GRID(Kind) SOLID_CELLS(Kind) \
void Kind##_CopyPreviousToCurrentForCell(int Door,int X,int Y,int Z){ GridCopy(Door,CellAt(Door,int3(X,Y,Z))); } \
void Kind##_GetGridValue(int Door,int X,int Y,int Z,int Value,out float Result){ Result=GridGet(Door,Value,CellAt(Door,int3(X,Y,Z))); } \
void Kind##_GetPreviousFloatValueAtIndex(int Door,int X,int Y,int Z,int Value,out float Result){ Result=GridGet(Door,Value,CellAt(Door,int3(X,Y,Z))); } \
void Kind##_GetPreviousVector3ValueAtIndex(int Door,int X,int Y,int Z,int Value,out float3 Result){ Result=GridGet3(Door,Value,CellAt(Door,int3(X,Y,Z))); } \
void Kind##_SetGridValue(int Door,int X,int Y,int Z,int Value,float To,out int Ignored){ Ignored=0; GridSet(Door,Value,CellAt(Door,int3(X,Y,Z)),To); } \
void Kind##_SetFloatValueAtIndex(int Door,int X,int Y,int Z,int Value,float To){ GridSet(Door,Value,CellAt(Door,int3(X,Y,Z)),To); } \
void Kind##_SetVector2ValueAtIndex(int Door,int X,int Y,int Z,int Value,float2 To){ GridSet(Door,Value,CellAt(Door,int3(X,Y,Z)),To); } \
void Kind##_SetVector3ValueAtIndex(int Door,int X,int Y,int Z,int Value,float3 To){ GridSet(Door,Value,CellAt(Door,int3(X,Y,Z)),To); } \
void Kind##_SetVector4ValueAtIndex(int Door,int X,int Y,int Z,int Value,float4 To){ GridSet(Door,Value,CellAt(Door,int3(X,Y,Z)),To); } \
void Kind##_GetFloatAttributeIndex(int Door,int Word,out int Value){ Value=Word; } \
void Kind##_GetVector2DAttributeIndex(int Door,int Word,out int Value){ Value=Word; } \
void Kind##_GetVectorAttributeIndex(int Door,int Word,out int Value){ Value=Word; } \
void Kind##_GetVector4AttributeIndex(int Door,int Word,out int Value){ Value=Word; } \
void Kind##_GetPreviousFloatValue(int Door,int Word,int X,int Y,int Z,out float Result){ Result=GridGet(Door,Word,CellAt(Door,int3(X,Y,Z))); } \
void Kind##_GetOutputGridFloatValue(int Door,int Word,int X,int Y,int Z,out float Result){ Result=GridGetWritten(Door,Word,CellAt(Door,int3(X,Y,Z))); } \
void Kind##_GetPreviousVector2DValue(int Door,int Word,int X,int Y,int Z,out float2 Result){ Result=GridGet2(Door,Word,CellAt(Door,int3(X,Y,Z))); } \
void Kind##_GetPreviousVectorValue(int Door,int Word,int X,int Y,int Z,out float3 Result){ Result=GridGet3(Door,Word,CellAt(Door,int3(X,Y,Z))); } \
void Kind##_GetPreviousVector4Value(int Door,int Word,int X,int Y,int Z,out float4 Result){ Result=GridGet4(Door,Word,CellAt(Door,int3(X,Y,Z))); } \
void Kind##_SetFloatValue(int Door,int Word,int X,int Y,int Z,float To){ GridSet(Door,Word,CellAt(Door,int3(X,Y,Z)),To); } \
void Kind##_SetVector2DValue(int Door,int Word,int X,int Y,int Z,float2 To){ GridSet(Door,Word,CellAt(Door,int3(X,Y,Z)),To); } \
void Kind##_SetVectorValue(int Door,int Word,int X,int Y,int Z,float3 To){ GridSet(Door,Word,CellAt(Door,int3(X,Y,Z)),To); } \
void Kind##_SetVector4Value(int Door,int Word,int X,int Y,int Z,float4 To){ GridSet(Door,Word,CellAt(Door,int3(X,Y,Z)),To); } \
void Kind##_SamplePreviousGridFloatValue(int Door,int Word,float3 Unit,out float Result){ Result=GridMix(Door,Word,Unit); } \
void Kind##_SamplePreviousGridVector2DValue(int Door,int Word,float3 Unit,out float2 Result){ Result=GridMix2(Door,Word,Unit); } \
void Kind##_SamplePreviousGridVector3Value(int Door,int Word,float3 Unit,out float3 Result){ Result=GridMix3(Door,Word,Unit); } \
void Kind##_SamplePreviousGridVector4Value(int Door,int Word,float3 Unit,out float4 Result){ Result=GridMix4(Door,Word,Unit); } \
void Kind##_SamplePreviousGridFloatAtIndex(int Door,float3 Unit,int Value,out float Result){ Result=GridMix(Door,Value,Unit); } \
void Kind##_SamplePreviousGridVector2AtIndex(int Door,float3 Unit,int Value,out float2 Result){ Result=GridMix2(Door,Value,Unit); } \
void Kind##_SamplePreviousGridVector3AtIndex(int Door,float3 Unit,int Value,out float3 Result){ Result=GridMix3(Door,Value,Unit); } \
void Kind##_SamplePreviousGridVector4AtIndex(int Door,float3 Unit,int Value,out float4 Result){ Result=GridMix4(Door,Value,Unit); } \
void Kind##_CubicSamplePreviousGridFloatAtIndex(int Door,float3 Unit,int Value,out float Result){ Result=GridSmooth(Door,Value,Unit,false); } \
void Kind##_CubicSamplePreviousGridVector2AtIndex(int Door,float3 Unit,int Value,out float2 Result){ Result=float2(GridSmooth(Door,Value,Unit,false),GridSmooth(Door,Value+1,Unit,false)); } \
void Kind##_CubicSamplePreviousGridVector3AtIndex(int Door,float3 Unit,int Value,out float3 Result){ Result=float3(GridSmooth(Door,Value,Unit,false),GridSmooth(Door,Value+1,Unit,false),GridSmooth(Door,Value+2,Unit,false)); }
SOLID_GRID(Grid3DCollection)
SOLID_GRID(Grid3DCollectionReader)
// ---- 足し込める格子。3 行目＝細かさ、始めの値
SOLID_CELLS(RasterizationGrid3D)
int RasterAt(int Door,int X,int Y,int Z,int Value){
    int At=CellAt(Door,int3(X,Y,Z));
    if(At<0||(uint)Value>=Constants[Door].z){ return -1; }
    return (int)(Constants[Door].x+Value*Constants[Door+1].w)+At;
}
int RasterWhole(int Door,float Value){ return (int)clamp(Value*asfloat(Constants[Door+2].x),-2147483648.0,2147483520.0); }
void RasterizationGrid3D_GetFloatGridValue(int Door,int X,int Y,int Z,int Value,out float Result){ int At=RasterAt(Door,X,Y,Z,Value); Result=0; if(At>=0){ Result=Storage[At]/asfloat(Constants[Door+2].x); } }
void RasterizationGrid3D_SetFloatGridValue(int Door,int X,int Y,int Z,int Value,float To,out int Ignored){ int At=RasterAt(Door,X,Y,Z,Value); Ignored=0; if(At>=0){ Storage[At]=RasterWhole(Door,To); } }
void RasterizationGrid3D_InterlockedAddFloatGridValue(int Door,int X,int Y,int Z,int Value,float To,out int Before){ int At=RasterAt(Door,X,Y,Z,Value); Before=0; if(At>=0){ InterlockedAdd(Storage[At],RasterWhole(Door,To),Before); } }
void RasterizationGrid3D_InterlockedAddFloatGridValueSafe(int Door,int X,int Y,int Z,int Value,float To,out int IsSafe){
    int At=RasterAt(Door,X,Y,Z,Value);
    IsSafe=1;
    if(At<0){ return; }
    int Add=RasterWhole(Door,To),Before;
    InterlockedAdd(Storage[At],Add,Before);
    int After=Before+Add;
    if(Add>0?After<Before:After>Before){ IsSafe=0; }
}
void RasterizationGrid3D_InterlockedMinFloatGridValue(int Door,int X,int Y,int Z,int Value,float To,out int Before){ int At=RasterAt(Door,X,Y,Z,Value); Before=0; if(At>=0){ InterlockedMin(Storage[At],RasterWhole(Door,To),Before); } }
void RasterizationGrid3D_InterlockedMaxFloatGridValue(int Door,int X,int Y,int Z,int Value,float To,out int Before){ int At=RasterAt(Door,X,Y,Z,Value); Before=0; if(At>=0){ InterlockedMax(Storage[At],RasterWhole(Door,To),Before); } }
// ---- 近くの粒の格子。1 行目＝数・番号・1 升の数
SOLID_CELLS(NeighborGrid3D)
void NeighborGrid3D_MaxNeighborsPerCell(int Door,out int Most){ Most=(int)Constants[Door].z; }
void NeighborGrid3D_NeighborGridIndexToLinear(int Door,int X,int Y,int Z,int Neighbor,out int At){ int3 Size=CellSize(Door); At=Neighbor+(int)Constants[Door].z*(X+Size.x*(Y+Size.y*Z)); }
void NeighborGrid3D_GetParticleNeighbor(int Door,int At,out int Index){ Index=0; if((uint)At<Constants[Door].z*Constants[Door+1].w){ Index=Storage[Constants[Door].y+At]; } }
void NeighborGrid3D_SetParticleNeighbor(int Door,int At,int Index,out int Ignored){ Ignored=0; if((uint)At<Constants[Door].z*Constants[Door+1].w){ Storage[Constants[Door].y+At]=Index; } }
void NeighborGrid3D_GetParticleNeighborCount(int Door,int At,out int Count){ Count=0; if((uint)At<Constants[Door+1].w){ Count=Storage[Constants[Door].x+At]; } }
void NeighborGrid3D_SetParticleNeighborCount(int Door,int At,int Add,out int Before){ Before=0; if((uint)At<Constants[Door+1].w){ InterlockedAdd(Storage[Constants[Door].x+At],Add,Before); } }
void NeighborGrid3D_AddParticle(int Door,int X,int Y,int Z,int Particle,out bool Success){
    int At=CellAt(Door,int3(X,Y,Z)),Before;
    Success=false;
    if(At<0){ return; }
    InterlockedAdd(Storage[Constants[Door].x+At],1,Before);
    if(Before>=(int)Constants[Door].z){ return; }
    Storage[Constants[Door].y+At*Constants[Door].z+Before]=Particle;
    Success=true;
}
// ---- 近くの粒の並び。1 行目＝升の先頭・入れた物・入れられる数・入れた数の場所、3 行目＝並べた始まり・並べた物
SOLID_CELLS(NeighborQuery)
void NeighborQuery_UnitToCellCornerFloatIndex(int Door,float3 Unit,out float3 At){ At=Unit*CellSize(Door); }
void NeighborQuery_AddParticle(int Door,bool Enabled,float3 Place,int Particle,int Tag,out bool Success){
    Success=false;
    if(!Enabled){ return; }
    int3 Cell=(int3)floor(Place);
    int At=CellAt(Door,Cell);
    if(At<0){ return; }
    int Slot;
    InterlockedAdd(Storage[Constants[Door].w],1,Slot);
    if((uint)Slot>=Constants[Door].z){ return; }
    float3 Gap=Place-Cell;
    int Near=min(62,(int)(dot(Gap,Gap)*(62.0/3)));
    int Entry=(int)Constants[Door].y+Slot*4,Next;
    InterlockedExchange(Storage[Constants[Door].x+At],Slot,Next);
    Storage[Entry]=Next;
    Storage[Entry+1]=Near;
    Storage[Entry+2]=Particle;
    Storage[Entry+3]=Tag;
    Success=true;
}
void NeighborQuery_GetParticleNeighborCount(int Door,int X,int Y,int Z,out int Count){ int At=CellAt(Door,int3(X,Y,Z)); Count=0; if(At>=0){ Count=Storage[Constants[Door+2].x+Constants[Door+1].w+At]; } }
void NeighborQuery_GetParticleNeighbor(int Door,int X,int Y,int Z,int Neighbor,out int Particle,out int Tag){
    int At=CellAt(Door,int3(X,Y,Z));
    Particle=-1;
    Tag=-1;
    if(At<0||Neighbor<0||Neighbor>=Storage[Constants[Door+2].x+Constants[Door+1].w+At]){ return; }
    int Entry=(int)Constants[Door+2].y+(Storage[Constants[Door+2].x+At]+Neighbor)*2;
    Particle=Storage[Entry];
    Tag=Storage[Entry+1];
}
// ---- 曲線。1 行目＝表・点の数−1、3 行目＝始まり・逆の幅
float4 CurveAt(int Door,float X,int Width){
    float At=saturate((X-asfloat(Constants[Door+2].x))*asfloat(Constants[Door+2].y))*Constants[Door].y;
    int A=(int)At,B=min(A+1,(int)Constants[Door].y);
    float4 Result=0;
    for(int Part=0;Part<Width;Part++){ Result[Part]=lerp(asfloat(Storage[Constants[Door].x+A*Width+Part]),asfloat(Storage[Constants[Door].x+B*Width+Part]),At-A); }
    return Result;
}
void Curve_SampleCurve(int Door,float X,out float Value){ Value=CurveAt(Door,X,1).x; }
void Vector2DCurve_SampleVector2DCurve(int Door,float X,out float2 Value){ Value=CurveAt(Door,X,2).xy; }
void VectorCurve_SampleVectorCurve(int Door,float X,out float3 Value){ Value=CurveAt(Door,X,3).xyz; }
void ColorCurve_SampleColorCurve(int Door,float X,out float4 Value){ Value=CurveAt(Door,X,4); }
void CurlNoise_SampleNoiseField(int Door,float3 At,out float3 Value){ Value=SwirlAt(At+asfloat(Constants[Door+2].xyz)); }
// ---- 粒を読む口。1 行目＝値・入れ物の大きさ・数の場所・自分の座標か、2 行目＝札の表・表の大きさ・札の値の場所、3 行目＝このコマに生まれた札・その数・生まれたコマ
int ReadCount(int Door){ return Constants[Door].y==0?0:Storage[Constants[Door].z]; }
bool ReadAble(int Door,int Word,int Index){ return Word>=0&&Index>=0&&Index<ReadCount(Door); }
int ReadPart(int Door,int Word,int Index){ return Storage[Constants[Door].x+Word*Constants[Door].y+Index]; }
void ParticleRead_GetNumParticles(int Door,out int Count){ Count=ReadCount(Door); }
void ParticleRead_GetLocalSpace(int Door,out bool Local){ Local=Constants[Door].w!=0; }
int ParticleOf(int Door,NiagaraID ID){
    if((uint)ID.Index>=Constants[Door+1].y){ return -1; }
    int Index=Storage[Constants[Door+1].x+ID.Index];
    if(Index<0||Index>=ReadCount(Door)||ReadPart(Door,(int)Constants[Door+1].z+1,Index)!=ID.AcquireTag){ return -1; }
    return Index;
}
void ParticleRead_GetParticleIndex(int Door,NiagaraID ID,out int Index){ Index=ParticleOf(Door,ID); }
void ParticleRead_GetParticleIndexFromIDTable(int Door,int At,out bool Valid,out int Index){ Index=-1; if((uint)At<Constants[Door+1].y){ Index=Storage[Constants[Door+1].x+At]; } Valid=Index>=0; }
void ParticleRead_GetFloatByIndex(int Door,int Word,int Index,out bool Valid,out float Value){ Valid=ReadAble(Door,Word,Index); Value=0; if(Valid){ Value=asfloat(ReadPart(Door,Word,Index)); } }
void ParticleRead_GetIntByIndex(int Door,int Word,int Index,out bool Valid,out int Value){ Valid=ReadAble(Door,Word,Index); Value=0; if(Valid){ Value=ReadPart(Door,Word,Index); } }
void ParticleRead_GetBoolByIndex(int Door,int Word,int Index,out bool Valid,out bool Value){ Valid=ReadAble(Door,Word,Index); Value=false; if(Valid){ Value=ReadPart(Door,Word,Index)!=0; } }
void ParticleRead_GetVector2DByIndex(int Door,int Word,int Index,out bool Valid,out float2 Value){ Valid=ReadAble(Door,Word,Index); Value=0; if(Valid){ Value=asfloat(int2(ReadPart(Door,Word,Index),ReadPart(Door,Word+1,Index))); } }
void ParticleRead_GetVectorByIndex(int Door,int Word,int Index,out bool Valid,out float3 Value){ Valid=ReadAble(Door,Word,Index); Value=0; if(Valid){ Value=asfloat(int3(ReadPart(Door,Word,Index),ReadPart(Door,Word+1,Index),ReadPart(Door,Word+2,Index))); } }
void ParticleRead_GetPositionByIndex(int Door,int Word,int Index,out bool Valid,out float3 Value){ ParticleRead_GetVectorByIndex(Door,Word,Index,Valid,Value); }
void ParticleRead_GetColorByIndex(int Door,int Word,int Index,out bool Valid,out float4 Value){ Valid=ReadAble(Door,Word,Index); Value=0; if(Valid){ Value=asfloat(int4(ReadPart(Door,Word,Index),ReadPart(Door,Word+1,Index),ReadPart(Door,Word+2,Index),ReadPart(Door,Word+3,Index))); } }
void ParticleRead_GetIDByIndex(int Door,int Word,int Index,out bool Valid,out NiagaraID Value){ Valid=ReadAble(Door,Word,Index); Value.Index=-1; Value.AcquireTag=-1; if(Valid){ Value.Index=ReadPart(Door,Word,Index); Value.AcquireTag=ReadPart(Door,Word+1,Index); } }
void ParticleRead_GetVectorByID(int Door,int Word,NiagaraID ID,out bool Valid,out float3 Value){ ParticleRead_GetVectorByIndex(Door,Word,ParticleOf(Door,ID),Valid,Value); }
void ParticleRead_GetPositionByID(int Door,int Word,NiagaraID ID,out bool Valid,out float3 Value){ ParticleRead_GetVectorByIndex(Door,Word,ParticleOf(Door,ID),Valid,Value); }
void ParticleRead_GetBoolByID(int Door,int Word,NiagaraID ID,out bool Valid,out bool Value){ ParticleRead_GetBoolByIndex(Door,Word,ParticleOf(Door,ID),Valid,Value); }
void ParticleRead_GetIDByID(int Door,int Word,NiagaraID ID,out bool Valid,out NiagaraID Value){ ParticleRead_GetIDByIndex(Door,Word,ParticleOf(Door,ID),Valid,Value); }
void ParticleRead_GetIDAtSpawnIndex(int Door,int At,out bool Valid,out NiagaraID ID){
    ID.Index=-1;
    ID.AcquireTag=-1;
    if((uint)At<Constants[Door+2].y){ ID.Index=Storage[Constants[Door+2].x+At]; }
    Valid=ID.Index>=0;
    if(Valid){ ID.AcquireTag=(int)Constants[Door+2].z; }
}
// ---- 便りの束。1 行目＝値・数・項目の数
void DataChannelRead_Num(int Door,out int Count){ Count=(int)Constants[Door].y; }
void DataChannelRead_Read(int Door,int Index,out bool Success){ Success=(uint)Index<Constants[Door].y; }
float4 ChannelAt(int Door,int Word,int Index){
    if(Word<0||(uint)Index>=Constants[Door].y){ return 0; }
    int At=(int)Constants[Door].x+(Index*(int)Constants[Door].z+Word)*4;
    return asfloat(int4(Storage[At],Storage[At+1],Storage[At+2],Storage[At+3]));
}
void ChannelValue(int Door,int Word,int Index,out float Value){ Value=ChannelAt(Door,Word,Index).x; }
void ChannelValue(int Door,int Word,int Index,out int Value){ Value=(int)ChannelAt(Door,Word,Index).x; }
void ChannelValue(int Door,int Word,int Index,out bool Value){ Value=ChannelAt(Door,Word,Index).x!=0; }
void ChannelValue(int Door,int Word,int Index,out float2 Value){ Value=ChannelAt(Door,Word,Index).xy; }
void ChannelValue(int Door,int Word,int Index,out float3 Value){ Value=ChannelAt(Door,Word,Index).xyz; }
void ChannelValue(int Door,int Word,int Index,out float4 Value){ Value=ChannelAt(Door,Word,Index); }
// ---- 目。20 行
void Camera_GetCameraPropertiesCPUGPU(int Door,out float3 Eye,out float3 Forward,out float3 Up,out float3 Right,out float2 Size,out float Near){
    Eye=asfloat(Constants[Door].xyz); Near=asfloat(Constants[Door].w); Forward=asfloat(Constants[Door+1].xyz); Up=asfloat(Constants[Door+2].xyz); Right=asfloat(Constants[Door+3].xyz); Size=asfloat(Constants[Door+4].xy);
}
void Camera_GetFieldOfView(int Door,out float Angle){ Angle=asfloat(Constants[Door+1].w); }
void Camera_GetViewSpaceTransformsGPU(int Door,out float4x4 ToView,out float4x4 FromView,out float4x4 ToCamera,out float4x4 FromCamera,out float4x4 ToClip,out float4x4 ToClipNoAA){
    ToView=ReadMatrix(Door+5); FromView=transpose(ToView); ToCamera=ToView; FromCamera=FromView; ToClip=ReadMatrix(Door+9); ToClipNoAA=ToClip;
}
// ---- 場面の面までの距離。1 行目＝物の表・物の数。長さは m に直して測り、cm で返す
#define SOLID_WORDS 40
float SolidDistance(int Table,float3 At,out float3 Local){
    float4 Point=float4(At,1);
    Local=float3(dot(Point,asfloat(int4(Storage[Table],Storage[Table+1],Storage[Table+2],Storage[Table+3]))),dot(Point,asfloat(int4(Storage[Table+4],Storage[Table+5],Storage[Table+6],Storage[Table+7]))),dot(Point,asfloat(int4(Storage[Table+8],Storage[Table+9],Storage[Table+10],Storage[Table+11]))));
    float3 Low=asfloat(int3(Storage[Table+13],Storage[Table+14],Storage[Table+15]));
    float Step=asfloat(Storage[Table+16]);
    int3 Size=int3(Storage[Table+17],Storage[Table+18],Storage[Table+19]);
    float3 Inside=clamp(Local,Low,Low+Size*Step);
    float3 Grid=clamp((Inside-Low)/Step-0.5,0,Size-1);
    int3 A=(int3)Grid;
    float3 Rate=Grid-A;
    float Sum=0;
    [loop]for(int Index=0;Index<8;Index++){
        int3 Side=int3(Index&1,(Index>>1)&1,Index>>2);
        int3 Cell=min(A+Side,Size-1);
        int Slot=(Cell.z*Size.y+Cell.y)*Size.x+Cell.x;
        float Value=f16tof32((uint)Storage[Storage[Table+20]+Slot/2]>>((Slot&1)*16));
        float3 Weight=select(Side==0,1-Rate,Rate);
        Sum+=Value*Weight.x*Weight.y*Weight.z;
    }
    return (Sum*Step+length(Local-Inside))*asfloat(Storage[Table+12]);
}
bool NearestSolid(int Door,float3 World,float Most,bool Moving,out int Found,out float Distance,out float3 Slope,out float3 Velocity){
    float3 At=float3(World.x,World.z,-World.y)*0.01,Local=0;
    Found=-1; Distance=Most*0.01; Slope=float3(0,0,1); Velocity=0;
    int Table=(int)Constants[Door].x,Count=(int)Constants[Door].y;
    if(any(!isfinite(At))){ return false; }
    [loop]for(int Index=0;Index<Count;Index++){
        int Item=Table+Index*SOLID_WORDS;
        if(Moving&&Storage[Item+21]==0){ continue; }
        float3 Low=asfloat(int3(Storage[Item+22],Storage[Item+23],Storage[Item+24])),High=asfloat(int3(Storage[Item+25],Storage[Item+26],Storage[Item+27]));
        float3 Gap=At-clamp(At,Low,High);
        if(Distance>=0&&dot(Gap,Gap)>=Distance*Distance&&any(Gap!=0)){ continue; }
        float3 Here;
        float Value=SolidDistance(Item,At,Here);
        if(Value<Distance){ Distance=Value; Found=Index; Local=Here; }
    }
    if(Found<0){ Distance=Most; return false; }
    int Near=Table+Found*SOLID_WORDS;
    float Wide=asfloat(Storage[Near+16])*asfloat(Storage[Near+12]);
    float3 Ignored;
    float3 Way=float3(SolidDistance(Near,At+float3(Wide,0,0),Ignored)-SolidDistance(Near,At-float3(Wide,0,0),Ignored),SolidDistance(Near,At+float3(0,Wide,0),Ignored)-SolidDistance(Near,At-float3(0,Wide,0),Ignored),SolidDistance(Near,At+float3(0,0,Wide),Ignored)-SolidDistance(Near,At-float3(0,0,Wide),Ignored));
    if(dot(Way,Way)>1e-12){ Way=normalize(Way); Slope=float3(Way.x,-Way.z,Way.y); }
    if(Storage[Near+21]!=0){
        float4 Point=float4(Local,1);
        int Old=Near+28;
        float3 Before=float3(dot(Point,asfloat(int4(Storage[Old],Storage[Old+1],Storage[Old+2],Storage[Old+3]))),dot(Point,asfloat(int4(Storage[Old+4],Storage[Old+5],Storage[Old+6],Storage[Old+7]))),dot(Point,asfloat(int4(Storage[Old+8],Storage[Old+9],Storage[Old+10],Storage[Old+11]))));
        float3 Moved=(At-Before)*100*asfloat(Constants[3].y);
        Velocity=float3(Moved.x,-Moved.z,Moved.y);
    }
    Distance*=100;
    return true;
}
void CollisionQuery_QueryMeshDistanceFieldGPU(int Door,float3 At,out float Distance,out float3 Slope,out bool Valid){ int Found; float3 Velocity; Valid=NearestSolid(Door,At,100000,false,Found,Distance,Slope,Velocity); }
// ---- カメラから見える面の値（エンジンの GpuSurfaces）。1 行＝始まり・横・縦・1 枚の語数。横が 0 なら無い
bool SeenAt(int Row,float2 At,out int Pixel){
    int2 Size=(int2)Constants[Row].yz;
    Pixel=0;
    if(any(Size<1)){ return false; }
    int2 Place=clamp((int2)floor(At*Size),0,Size-1);
    Pixel=(int)Constants[Row].x+Place.y*Size.x+Place.x;
    return true;
}
float4 SeenBytes(int Slot){ uint Packed=(uint)Storage[Slot]; return float4(Packed&255,(Packed>>8)&255,(Packed>>16)&255,Packed>>24)/255.0; }
/// 何も無い所は、とても遠い。
float SeenDepth(int Row,int Pixel){ float Metres=asfloat(Storage[Pixel+(int)Constants[Row].w*2]); return Metres>0?Metres*100:1e8; }
float3 SeenNormal(int Row,int Pixel){ float3 Way=SeenBytes(Pixel+(int)Constants[Row].w).xyz*2-1; return normalize(float3(Way.x,-Way.z,Way.y)+float3(0,0,1e-6)); }
/// 点と同じ画素に見える面。2 行目＝見える面、3 行目＝目、5～7 行目＝目の前・右・上（右と上は、画面の端までの傾きを掛けた物）
void CollisionQuery_QuerySceneDepthGPU(int Door,float3 At,out float Depth,out float3 Eye,out bool Inside,out float3 Place,out float3 Normal){
    Eye=asfloat(Constants[Door+2].xyz);
    Depth=-1; Inside=false; Place=0; Normal=float3(0,0,1);
    float3 Forward=asfloat(Constants[Door+4].xyz),Right=asfloat(Constants[Door+5].xyz),Up=asfloat(Constants[Door+6].xyz);
    float Far=dot(At-Eye,Forward);
    if(Far<=0){ return; }
    float2 Side=float2(dot(At-Eye,Right)/dot(Right,Right),dot(At-Eye,Up)/dot(Up,Up))/Far;
    int Pixel;
    if(any(abs(Side)>1)||!SeenAt(Door+1,Side*float2(0.5,-0.5)+0.5,Pixel)){ return; }
    Inside=true;
    Depth=SeenDepth(Door+1,Pixel);
    Place=Eye+(Forward+Right*Side.x+Up*Side.y)*Depth;
    if(Depth<1e8){ Normal=SeenNormal(Door+1,Pixel); }
}
void RigidMeshCollisionQuery_GetClosestElement(int Door,float3 At,float Time,out int Found){ float Distance; float3 Slope,Velocity; NearestSolid(Door,At,100000,true,Found,Distance,Slope,Velocity); }
void RigidMeshCollisionQuery_GetClosestPointSimple(int Door,float3 At,float Step,out float Distance,out float3 Velocity){ int Found; float3 Slope; if(!NearestSolid(Door,At,100000,true,Found,Distance,Slope,Velocity)){ Distance=0; } }
void RigidMeshCollisionQuery_GetClosestPointMeshDistanceFieldNoNormal(int Door,float3 At,float Step,float Time,float Most,out float Distance,out float3 Place,out float3 Velocity){
    int Found; float3 Slope;
    Place=0;
    if(NearestSolid(Door,At,100000,true,Found,Distance,Slope,Velocity)){ Place=At-Slope*Distance; } else { Distance=1e38; }
}
void RigidMeshCollisionQuery_GetElementPointMeshDistanceFieldNoNormal(int Door,float3 At,float Step,float Time,float Most,int Element,out float Distance,out float3 Velocity){ int Found; float3 Slope; if(!NearestSolid(Door,At,100000,true,Found,Distance,Slope,Velocity)){ Distance=1e38; } }
// ---- 地面の高さ。1 行目＝高さの表、2 行目＝数、3 行目＝始まりと逆の幅
void Landscape_GetHeight(int Door,float3 At,out float Height,out bool Valid){
    Height=0; Valid=false;
    int2 Size=(int2)Constants[Door+1].xy;
    if(any(Size<2)){ return; }
    float2 Place=(At.xy-asfloat(Constants[Door+2].xy))*asfloat(Constants[Door+2].zw)*(Size-1);
    if(any(Place<0)||any(Place>Size-1)){ return; }
    int2 A=min((int2)Place,Size-2);
    float2 Rate=Place-A;
    int Start=(int)Constants[Door].x+A.y*Size.x+A.x;
    float4 V=asfloat(int4(Storage[Start],Storage[Start+1],Storage[Start+Size.x],Storage[Start+Size.x+1]));
    if(any(V<-1e30)){ return; }
    Height=lerp(lerp(V.x,V.y,Rate.x),lerp(V.z,V.w,Rate.x),Rate.y);
    Valid=true;
}
// ---- 見える面の値。1 行目＝見える面。画面の全体に描くので、UE の「画面の一部だけに描くときのずらし」（Offset）は要らない
void GBuffer_DecodeDepth(int Door,float2 At,bool Offset,out bool Valid,out float Value){ int Pixel; Value=0; Valid=SeenAt(Door,At,Pixel); if(Valid){ Value=SeenDepth(Door,Pixel); } }
void GBuffer_DecodeBaseColor(int Door,float2 At,bool Offset,out bool Valid,out float3 Value){ int Pixel; Value=0; Valid=SeenAt(Door,At,Pixel); if(Valid){ float3 Root=SeenBytes(Pixel).xyz; Value=Root*Root; } }
void GBuffer_DecodeWorldNormal(int Door,float2 At,bool Offset,out bool Valid,out float3 Value){ int Pixel; Value=0; Valid=SeenAt(Door,At,Pixel); if(Valid&&SeenDepth(Door,Pixel)<1e8){ Value=SeenNormal(Door,Pixel); } }
void GBuffer_DecodeRoughness(int Door,float2 At,bool Offset,out bool Valid,out float Value){ int Pixel; Value=0; Valid=SeenAt(Door,At,Pixel); if(Valid){ Value=SeenBytes(Pixel+(int)Constants[Door].w).w; } }
void GBuffer_DecodeMetallic(int Door,float2 At,bool Offset,out bool Valid,out float Value){ int Pixel; Value=0; Valid=SeenAt(Door,At,Pixel); if(Valid){ Value=SeenBytes(Pixel).w; } }
// ---- 画像。1 点は 16 ビットの小数 4 つ（2 語）。1 行目＝始まり・1 行の語数・横に並べた断面の数、2 行目＝大きさ
int PixelAt(int Door,int3 At){ int3 Size=CellSize(Door); int Tiles=max((int)Constants[Door].z,1); return (int)Constants[Door].x+(At.z/Tiles*Size.y+At.y)*(int)Constants[Door].y+(At.z%Tiles*Size.x+At.x)*2; }
float4 PixelGet(int Door,int3 At){
    if(any((uint3)At>=Constants[Door+1].xyz)){ return 0; }
    int Slot=PixelAt(Door,At);
    uint2 V=uint2(Storage[Slot],Storage[Slot+1]);
    return float4(f16tof32(V.x),f16tof32(V.x>>16),f16tof32(V.y),f16tof32(V.y>>16));
}
void PixelSet(int Door,int3 At,float4 Value){
    if(any((uint3)At>=Constants[Door+1].xyz)){ return; }
    int Slot=PixelAt(Door,At);
    uint4 V=f32tof16(clamp(Value,-65504,65504));
    Storage[Slot]=(int)(V.x|V.y<<16);
    Storage[Slot+1]=(int)(V.z|V.w<<16);
}
float4 PixelMix(int Door,float3 Unit,bool Repeat){
    int3 Size=max(CellSize(Door),1);
    float3 At=Unit*Size-0.5;
    int3 A=(int3)floor(At);
    float3 Rate=At-A;
    float4 Sum=0;
    [loop]for(int Index=0;Index<(Size.z==1?4:8);Index++){
        int3 Side=int3(Index&1,(Index>>1)&1,Index>>2);
        int3 Cell=A+Side;
        Cell=Repeat?((Cell%Size)+Size)%Size:clamp(Cell,0,Size-1);
        float3 Weight=select(Side==0,1-Rate,Rate);
        if(Size.z==1){ Cell.z=0; Weight.z=1; }
        Sum+=PixelGet(Door,Cell)*Weight.x*Weight.y*Weight.z;
    }
    return Sum;
}
void Texture_SampleTexture2D(int Door,float2 At,float Level,out float4 Value){ Value=PixelMix(Door,float3(At,0),true); }
void VectorField_SampleField(int Door,float3 At,out float3 Value){ Value=PixelMix(Door,(At-asfloat(Constants[Door+2].xyz))*asfloat(Constants[Door+3].xyz),Constants[Door+2].w!=0).xyz; }
void RenderTarget2D_GetRenderTargetSize(int Door,out int X,out int Y){ X=CellSize(Door).x; Y=CellSize(Door).y; }
void RenderTarget2D_LinearToIndex(int Door,int At,out int X,out int Y){ int Wide=max(CellSize(Door).x,1); X=At%Wide; Y=At/Wide; }
void RenderTarget2D_SetRenderTargetValue(int Door,bool Enabled,int X,int Y,float4 Value){ if(Enabled){ PixelSet(Door,int3(X,Y,0),Value); } }
void RenderTargetVolume_GetRenderTargetSize(int Door,out int X,out int Y,out int Z){ int3 Size=CellSize(Door); X=Size.x; Y=Size.y; Z=Size.z; }
void RenderTargetVolume_ExecToIndex(int Door,out int X,out int Y,out int Z){ int3 Size=max(CellSize(Door),1); X=GLinearThreadId%Size.x; Y=GLinearThreadId/Size.x%Size.y; Z=GLinearThreadId/(Size.x*Size.y); }
void RenderTargetVolume_SetRenderTargetValue(int Door,bool Enabled,int X,int Y,int Z,float4 Value){ if(Enabled){ PixelSet(Door,int3(X,Y,Z),Value); } }
void RenderTargetVolume_GetRenderTargetValue(int Door,int X,int Y,int Z,out float4 Value){ Value=PixelGet(Door,int3(X,Y,Z)); }
void RenderTargetVolume_SampleRenderTargetValue(int Door,float3 At,float Level,out float4 Value){ Value=PixelMix(Door,At,false); }
// ---- 計算が作る形。1 行目＝頂点・頂点の数・索引・索引の数。頂点 1 つは 18 語
void PutFloats(int At,float4 Value,int Count){ for(int Part=0;Part<Count;Part++){ Storage[At+Part]=asint(Value[Part]); } }
void DynamicMesh_SetTriangleVertices(int Door,bool Execute,int Triangle,int A,int B,int C){
    if(!Execute||Triangle<0||(uint)(Triangle*3+2)>=Constants[Door].w){ return; }
    int At=(int)Constants[Door].z+Triangle*3;
    Storage[At]=A; Storage[At+1]=B; Storage[At+2]=C;
}
void DynamicMesh_SetVertexData(int Door,bool Execute,int Vertex,float3 Position,float3 X,float3 Y,float3 Z,float2 Uv,float4 Color){
    if(!Execute||(uint)Vertex>=Constants[Door].y){ return; }
    int At=(int)Constants[Door].x+Vertex*18;
    PutFloats(At,float4(Position,0),3); PutFloats(At+3,float4(X,0),3); PutFloats(At+6,float4(Y,0),3); PutFloats(At+9,float4(Z,0),3); PutFloats(At+12,float4(Uv,0,0),2); PutFloats(At+14,Color,4);
}
