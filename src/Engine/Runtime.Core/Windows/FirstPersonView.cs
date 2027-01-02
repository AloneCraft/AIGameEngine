using System.Numerics;
using AIGameEngine.Entities;
using RenderCamera=AIGameEngine.Rendering.View.RenderCamera;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 1つのメッシュをどう描画するかを指定する（ADR-0078/M0107）。UEのプリミティブコンポーネントにおけるOwnerNoSee／OnlyOwnerSeeとCastShadowに相当する。
/// <see cref="VisibleToCamera"/>が無効なメッシュはカメラに映らないが、影は落とす（例：一人称キャラクターのボディ）。
/// <see cref="CastsShadow"/>が無効なら映るが、影は落とさない（例：一人称視点の腕）。このコンポーネントがないEntityは通常どおり描画され、影も落とす。
/// 両方を無効にすると完全に隠れ、間接光にも、光る面としても働かない。
/// </summary>
/// <name ja="メッシュの表示" en="Mesh visibility" es="Visibilidad de malla" zh="网格体可见性" ko="메시 표시"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,10)]
public struct MeshVisibility(){
    /// <name ja="カメラに映る" en="Visible to camera" es="Visible para la cámara" zh="对相机可见" ko="카메라에 표시"/>
    public bool VisibleToCamera=true;
    /// <name ja="影を落とす" en="Cast shadow" es="Proyectar sombra" zh="投射阴影" ko="그림자 드리우기"/>
    public bool CastsShadow=true;
    /// <summary>
    /// 間接光に関わるか（UE の bAffectDynamicIndirectLighting）。無効にすると、映っていても光をはね返さず、さえぎらず、光る面としても働かない。
    /// 場面を囲む空の球のような、光の計算では無い物として扱いたい飾りに使う。
    /// </summary>
    /// <summary xml:lang="en">Whether it takes part in indirect light (UE's bAffectDynamicIndirectLighting). When disabled, even if visible, it does not bounce or block light, nor act as an emissive surface.</summary>
    /// <summary xml:lang="es">Si participa en la luz indirecta (bAffectDynamicIndirectLighting de UE). Desactivado, aunque se vea, no rebota ni bloquea la luz ni actúa como superficie emisora.</summary>
    /// <summary xml:lang="zh">是否参与间接光照（UE 的 bAffectDynamicIndirectLighting）。禁用后，即使可见，也不反射、不遮挡光线，也不作为发光面。</summary>
    /// <summary xml:lang="ko">간접광에 관여하는지 여부(UE의 bAffectDynamicIndirectLighting). 끄면 보이더라도 빛을 반사하거나 가리지 않고, 빛나는 면으로도 작용하지 않습니다.</summary>
    /// <name ja="間接光に関わる" en="Affects indirect light" es="Afecta a la luz indirecta" zh="影响间接光照" ko="간접광에 영향"/>
    public bool AffectsIndirectLight=true;
}
/// <summary>
/// ゲーム実行中に変更する、メッシュのマテリアル発光係数（ADR-0078/M0109）。UEの動的マテリアルインスタンスにスカラー値を与え、
/// 発光入力を変更する方式に相当する。Vehicleのブレーキライト（<c>BrakeLightPower</c>）が使用例。
/// メッシュのマテリアルはそれぞれ固有の発光色とテクスチャを保持し、これらに<see cref="Scale"/>を掛ける。
/// このコンポーネントのないEntityは、アセット作成時のマテリアルで描画する。
/// </summary>
/// <name ja="メッシュの発光" en="Mesh emissive" es="Emisión de malla" zh="网格体自发光" ko="메시 발광"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,12)]
public struct MeshEmissive(){
    /// <summary>マテリアルの発光に掛ける係数（0以上。1ならアセット作成時の値のまま）。</summary>
    /// <summary xml:lang="en">Factor multiplied onto the material's emission (0 or more; 1 keeps the asset's original value).</summary>
    /// <summary xml:lang="es">Factor que multiplica la emisión del material (0 o más; 1 mantiene el valor original del recurso).</summary>
    /// <summary xml:lang="zh">乘到材质自发光上的系数（不小于 0。1 表示保持资产制作时的值）。</summary>
    /// <summary xml:lang="ko">머티리얼의 발광에 곱하는 계수(0 이상. 1이면 애셋 제작 시 값 그대로).</summary>
    /// <name ja="発光の倍率" en="Emissive scale" es="Escala de emisión" zh="自发光缩放" ko="발광 배율"/>
    public float Scale=1f;
}
/// <summary>
/// UEのプリミティブに対する一人称描画（FirstPersonPrimitiveType.FIRST_PERSON、ADR-0078/M0107）。
/// メッシュはカメラの水平視野角をビュー本来の<see cref="DefaultFieldOfViewDegrees"/>ではなく<see cref="FieldOfViewDegrees"/>とし、
/// 壁に突き出ないよう<see cref="Scale"/>でカメラ側へ寄せて描画する。どちらもメッシュのカメラ空間位置を変更する
///（<see cref="FirstPersonViewWarp"/>）ため、レンダラーに別の投影処理は不要。
/// </summary>
/// <name ja="一人称の描画" en="First person view" es="Vista en primera persona" zh="第一人称视图" ko="1인칭 뷰"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,11)]
public struct FirstPersonView(){
    /// <summary>UEのFirstPersonFieldOfView（水平角）。FirstPersonテンプレートでは70。</summary>
    /// <summary xml:lang="en">UE's FirstPersonFieldOfView (horizontal). 70 in the FirstPerson template.</summary>
    /// <summary xml:lang="es">FirstPersonFieldOfView de UE (horizontal). 70 en la plantilla FirstPerson.</summary>
    /// <summary xml:lang="zh">UE 的 FirstPersonFieldOfView（水平角）。FirstPerson 模板中为 70。</summary>
    /// <summary xml:lang="ko">UE의 FirstPersonFieldOfView(수평각). FirstPerson 템플릿에서는 70.</summary>
    /// <name ja="一人称の視野角" en="First person FOV" es="Campo de visión en primera persona" zh="第一人称视野" ko="1인칭 시야각"/>
    public float FieldOfViewDegrees=70f;
    /// <summary>カメラの描画に使う水平視野角（カメラマネージャーのDefaultFOV）。FirstPersonテンプレートでは90。</summary>
    /// <summary xml:lang="en">Horizontal field of view used to render the camera (the camera manager's DefaultFOV). 90 in the FirstPerson template.</summary>
    /// <summary xml:lang="es">Campo de visión horizontal usado para dibujar la cámara (DefaultFOV del gestor de cámara). 90 en la plantilla FirstPerson.</summary>
    /// <summary xml:lang="zh">相机绘制使用的水平视野角（相机管理器的 DefaultFOV）。FirstPerson 模板中为 90。</summary>
    /// <summary xml:lang="ko">카메라 렌더링에 쓰는 수평 시야각(카메라 매니저의 DefaultFOV). FirstPerson 템플릿에서는 90.</summary>
    /// <name ja="カメラの視野角" en="Camera FOV" es="Campo de visión de cámara" zh="相机视野" ko="카메라 시야각"/>
    public float DefaultFieldOfViewDegrees=90f;
    /// <summary>UEのFirstPersonScale。FirstPersonテンプレートでは0.6。</summary>
    /// <summary xml:lang="en">UE's FirstPersonScale. 0.6 in the FirstPerson template.</summary>
    /// <summary xml:lang="es">FirstPersonScale de UE. 0.6 en la plantilla FirstPerson.</summary>
    /// <summary xml:lang="zh">UE 的 FirstPersonScale。FirstPerson 模板中为 0.6。</summary>
    /// <summary xml:lang="ko">UE의 FirstPersonScale. FirstPerson 템플릿에서는 0.6.</summary>
    /// <name ja="一人称の縮尺" en="First person scale" es="Escala en primera persona" zh="第一人称缩放" ko="1인칭 스케일"/>
    public float Scale=0.6f;
}
/// <summary>メッシュに一人称視野角とスケールを適用するカメラ空間内の変換。</summary>
public static class FirstPersonViewWarp{
    /// <summary>
    /// メッシュの画面位置を広げる倍率：<c>tan(default / 2) / tan(first person / 2)</c>。
    /// カメラ本来の投影で見たとき、カメラ空間の点(x, y, z)が、狭い一人称投影と同じ深度で置かれる位置に見えるよう、xとyにこの値を掛ける。
    /// 視野角が0～180度の範囲外なら1を返す。
    /// </summary>
    public static float Spread(in FirstPersonView View){
        if(!(View.FieldOfViewDegrees>0f&&View.FieldOfViewDegrees<180f)||!(View.DefaultFieldOfViewDegrees>0f&&View.DefaultFieldOfViewDegrees<180f)){
            return 1f;
        }
        return MathF.Tan(View.DefaultFieldOfViewDegrees*MathF.PI/360f)/MathF.Tan(View.FieldOfViewDegrees*MathF.PI/360f);
    }
    /// <summary>
    /// オブジェクトのカメラ相対ワールド行列の後に掛け、一人称プリミティブにする行ベクトル行列。
    /// カメラ座標系のxとyに<see cref="Spread"/>を掛け、すべての要素に<see cref="FirstPersonView.Scale"/>を掛けて視点周りにスケールする。
    /// スケールが正でない場合は単位行列。
    /// </summary>
    public static Matrix4x4 Matrix(in RenderCamera Camera,in FirstPersonView View){
        if(!(View.Scale>0f)||!float.IsFinite(View.Scale)){
            return Matrix4x4.Identity;
        }
        var Spread=FirstPersonViewWarp.Spread(View);
        var Eye=Camera.GetEyePosition();
        var Rotation=Camera.GetView();
        Rotation.M41=0f;
        Rotation.M42=0f;
        Rotation.M43=0f;
        if(!Matrix4x4.Invert(Rotation,out var Inverse)){
            return Matrix4x4.Identity;
        }
        var Scale=Matrix4x4.CreateScale(View.Scale*Spread,View.Scale*Spread,View.Scale);
        return Matrix4x4.CreateTranslation(-Eye)*Rotation*Scale*Inverse*Matrix4x4.CreateTranslation(Eye);
    }
}
