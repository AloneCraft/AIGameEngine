using System.Numerics;
namespace AIGameEngine.Engine.Rendering.Pipeline;
/// <summary>点光源のキューブ面とスポットライトの投影面に共通のページ格子。</summary>
public static class LocalShadowPages{
    public const int Side=8;
    public const int Count=Side*Side;
    public const int PhysicalSize=PhysicalShadowAtlasPlan.TileSizePixels/Side;
    public const int Gutter=2;
    public const int Interior=PhysicalSize-2*Gutter;
    private const float GuardScale=(float)(Side*Interior)/(Side*Interior+2*Gutter);
    public static Matrix4x4 FaceGuardBand{get;}=Matrix4x4.CreateScale(GuardScale,GuardScale,1f);
    public static Matrix4x4 ProjectionForPage(Matrix4x4 ViewProjection,int Page)=>ViewProjection*CropForPage(Page);
    public static Matrix4x4 CropForPage(int Page){
        var Scale=(float)(Side*Interior)/PhysicalSize;
        var CenterX=(2f*(Page%Side)+1f)/Side-1f;
        var CenterY=1f-(2f*(Page/Side)+1f)/Side;
        // 透視除算の前に xy のみを切り出す。投影深度と w は元の面と共通。
        var Crop=Matrix4x4.CreateScale(Scale,Scale,1f);
        Crop.M41=-CenterX*Scale;
        Crop.M42=-CenterY*Scale;
        return Crop;
    }
    public static ShadowAtlasTile PhysicalTile(ShadowAtlasTile Face,int Slot)=>new(
        Face.Index,Face.X+(Slot%Side)*PhysicalSize,Face.Y+(Slot/Side)*PhysicalSize,PhysicalSize,PhysicalSize);
    public static bool Intersects(Vector3 Minimum,Vector3 Maximum,in Matrix4x4 Projection){
        var AllOutside=63;
        for(var I=0;I<8;I++){
            float 選んだ値;
            if((I&1)==0){
                選んだ値=Minimum.X;
            }else{
                選んだ値=Maximum.X;
            }
            float 選んだ値3;
            if((I&2)==0){
                選んだ値3=Minimum.Y;
            }else{
                選んだ値3=Maximum.Y;
            }
            float 選んだ値5;
            if((I&4)==0){
                選んだ値5=Minimum.Z;
            }else{
                選んだ値5=Maximum.Z;
            }
            var P=Vector4.Transform(new Vector4(選んだ値,選んだ値3,
                選んだ値5,1f),Projection);
            int 選んだ値2;
            if(P.X<-P.W){
                選んだ値2=1;
            }else{
                選んだ値2=0;
            }
            int 選んだ値4;
            if(P.X>P.W){
                選んだ値4=2;
            }else{
                選んだ値4=0;
            }
            int 前の値=選んだ値2|選んだ値4;
            int 選んだ値6;
            if(P.Y<-P.W){
                選んだ値6=4;
            }else{
                選んだ値6=0;
            }
            int 前の値2=前の値|選んだ値6;
            int 選んだ値7;
            if(P.Y>P.W){
                選んだ値7=8;
            }else{
                選んだ値7=0;
            }
            int 前の値3=前の値2|選んだ値7;
            int 選んだ値8;
            if(P.Z<0f){
                選んだ値8=16;
            }else{
                選んだ値8=0;
            }
            int 前の値4=前の値3
                |選んだ値8;
            int 選んだ値9;
            if(P.Z>P.W){
                選んだ値9=32;
            }else{
                選んだ値9=0;
            }
            AllOutside&=前の値4|選んだ値9;
            if(AllOutside==0){return true;}
        }
        return false;
    }
}
