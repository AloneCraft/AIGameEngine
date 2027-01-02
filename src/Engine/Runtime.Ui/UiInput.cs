using AIGameEngine.Authoring;
using AIGameEngine.Entities;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 画面の部品に渡す入力。ゲームの System が、自分の入力の割り当てから毎フレーム書く。どの Entity に付けてもよい。付いた物が無ければ、部品は見えるだけになる。
/// <see cref="UiScreen"/> は <see cref="SystemPhase.FrameInput"/> で読む。書く System にも同じ時期を付け、<c>[RunsBefore(typeof(UiScreenBegin))]</c> と書くと、押した同じフレームに効く。
/// </summary>
/// <name ja="UI 入力" en="UI input" es="Entrada de interfaz" zh="UI 输入" ko="UI 입력"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,30)]
public struct UiInput(){
    /// <summary>カーソルで指す。視点をマウスで動かしている間は false にする。</summary>
    /// <summary xml:lang="en">Point with the cursor. Set to false while the mouse is moving the view.</summary>
    /// <summary xml:lang="es">Señala con el cursor. Ponlo en false mientras el ratón mueve la vista.</summary>
    /// <summary xml:lang="zh">用光标指向。用鼠标移动视角时设为 false。</summary>
    /// <summary xml:lang="ko">커서로 가리킨다. 마우스로 시점을 움직이는 동안은 false로 한다.</summary>
    /// <name ja="カーソルを使う" en="Use pointer" es="Usar puntero" zh="使用指针" ko="포인터 사용"/>
    public bool UsePointer=true;
    /// <summary>カーソルのボタンが押されているか。</summary>
    /// <summary xml:lang="en">Whether the cursor button is pressed.</summary>
    /// <summary xml:lang="es">Si el botón del cursor está pulsado.</summary>
    /// <summary xml:lang="zh">光标按钮是否按下。</summary>
    /// <summary xml:lang="ko">커서 버튼이 눌려 있는지.</summary>
    /// <name ja="ボタン押下中" en="Button held" es="Botón pulsado" zh="按钮按住" ko="버튼 누름"/>
    public bool Held;
    /// <summary>選ぶ物を動かす向き（右と下が正、-1～1）。押し続けると、間をあけて繰り返す。</summary>
    /// <summary xml:lang="en">Direction to move the selection (right and down are positive, -1 to 1). Holding repeats at intervals.</summary>
    /// <summary xml:lang="es">Dirección en que se mueve la selección (derecha y abajo son positivas, -1 a 1). Si se mantiene, se repite a intervalos.</summary>
    /// <summary xml:lang="zh">移动选中项的方向（右和下为正，-1～1）。持续按住会间隔重复。</summary>
    /// <summary xml:lang="ko">선택을 움직이는 방향(오른쪽과 아래가 양수, -1～1). 계속 누르면 간격을 두고 반복한다.</summary>
    /// <name ja="移動 X" en="Move X" es="Movimiento X" zh="移动 X" ko="이동 X"/>
    public float MoveX;
    /// <name ja="移動 Y" en="Move Y" es="Movimiento Y" zh="移动 Y" ko="이동 Y"/>
    public float MoveY;
    /// <summary>選んだ物を決めるボタンが押されているか。</summary>
    /// <summary xml:lang="en">Whether the button that confirms the selection is pressed.</summary>
    /// <summary xml:lang="es">Si está pulsado el botón que confirma la selección.</summary>
    /// <summary xml:lang="zh">确认所选项的按钮是否按下。</summary>
    /// <summary xml:lang="ko">선택한 것을 결정하는 버튼이 눌려 있는지.</summary>
    /// <name ja="決定" en="Submit" es="Aceptar" zh="确定" ko="결정"/>
    public bool Submit;
    /// <summary>1 つ戻るボタンが押されているか。</summary>
    /// <summary xml:lang="en">Whether the back button is pressed.</summary>
    /// <summary xml:lang="es">Si está pulsado el botón de volver.</summary>
    /// <summary xml:lang="zh">返回按钮是否按下。</summary>
    /// <summary xml:lang="ko">하나 뒤로 가는 버튼이 눌려 있는지.</summary>
    /// <name ja="戻る" en="Cancel" es="Cancelar" zh="取消" ko="취소"/>
    public bool Cancel;
    /// <summary>このフレームに一覧を送る行の数（下が正）。</summary>
    /// <summary xml:lang="en">Number of list rows to scroll this frame (down is positive).</summary>
    /// <summary xml:lang="es">Filas de la lista que se desplazan en este fotograma (abajo es positivo).</summary>
    /// <summary xml:lang="zh">本帧列表滚动的行数（向下为正）。</summary>
    /// <summary xml:lang="ko">이 프레임에 목록을 넘기는 줄 수(아래가 양수).</summary>
    /// <name ja="スクロール行数" en="Scroll" es="Desplazamiento" zh="滚动行数" ko="스크롤"/>
    public float Scroll;
    /// <summary>このフレームに押された 1 文字。画面ファイルの <c>access</c> と比べる。</summary>
    /// <summary xml:lang="en">One character pressed this frame. Compared with <c>access</c> in the screen file.</summary>
    /// <summary xml:lang="es">Un carácter pulsado en este fotograma. Se compara con <c>access</c> del archivo de pantalla.</summary>
    /// <summary xml:lang="zh">本帧按下的一个字符。与画面文件的 <c>access</c> 比较。</summary>
    /// <summary xml:lang="ko">이 프레임에 눌린 문자 하나. 화면 파일의 <c>access</c>와 비교한다.</summary>
    /// <name ja="入力文字" en="Access key" es="Tecla de acceso" zh="访问键" ko="액세스 키"/>
    public string Access="";
}
