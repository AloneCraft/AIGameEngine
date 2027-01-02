using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring.Dcc;

/// <summary>置いた演出ごとに、役の相手を決める操作。時間割のファイルは共有し、相手はシーンの、演出の下に書く。</summary>
public static class DccTimelineCast{
    private static readonly string[] Pose=["Position","Rotation","Scale"];

    /// <summary>役の相手を、シーンの別の物に替える。もうキーのある役なら、その物の始まりの姿から動かす。</summary>
    public static DccRoleAssignment Recast(Document Scene,DccTimelineDocument Document,string PlayerId,string Role,string NodeId){
        ArgumentNullException.ThrowIfNull(Scene);
        ArgumentNullException.ThrowIfNull(Document);
        var Root=DccTimelineScene.RootOf(Scene.Text);
        var Player=SceneEditing.SequencePlayer(Root,PlayerId)??throw new InvalidOperationException(T("その演出は、開いているシーンにありません。","That sequence is not in the open scene.","Esa secuencia no está en la escena abierta.","该演出不在当前打开的场景中。","그 연출은 열려 있는 씬에 없습니다."));
        var Node=DccTimelineRoles.RequireActor(Root,NodeId);
        var Title=(string?)Node["name"]??"";
        var Parts=DccTimelineRoles.PartsOf(Document,Role);
        if(DccTimelineRoles.RoleOf(Root,Player,Document,Node) is {} Mine){
            if(Mine!=Role){throw new InvalidOperationException(T($"「{Title}」は、この演出で「{Mine}」の役をやっています。先に「{Mine}」の相手を外してください。",$"“{Title}” already plays the role “{Mine}” in this sequence. First remove “{Mine}” from its role.",$"«{Title}» ya interpreta «{Mine}» en esta secuencia. Quite primero la asignación de «{Mine}».",$"“{Title}”在此演出中已担任“{Mine}”角色。请先解除“{Mine}”的对象。",$"‘{Title}’은(는) 이 연출에서 ‘{Mine}’ 역할을 하고 있습니다. 먼저 ‘{Mine}’의 상대를 해제하세요."));}
            return new(SceneEditing.CastSequenceRole(Scene,PlayerId,Role,NodeId,null,Parts,out _),Role,"");
        }
        bool? FromStart=null;
        var Note="";
        if(Pose.Any(Item=>DccTimelineRoles.HasKeys(Document,Role,Item))){
            // 手本の向きは、相手を替える前の物から読む。
            Remember(Document,Scene.Text,PlayerId,Role);
            (FromStart,Note)=(true,T($"「{Title}」の、始まった時の姿から動かします。",$"It will move “{Title}” from its pose at the start.",$"Moverá «{Title}» desde su pose al inicio.",$"将从“{Title}”开始时的姿态进行运动。",$"‘{Title}’이(가) 시작할 때의 모습에서 움직입니다."));
        }
        var Text=SceneEditing.CastSequenceRole(Scene,PlayerId,Role,NodeId,FromStart,Parts,out var Lost);
        if(Lost.Count>0){Note+=T($"「{string.Join("」「",Lost)}」に当たる物が中にないため、その動きは出ません。",$"There is nothing inside matching “{string.Join("」「",Lost)}”, so that motion will not appear.",$"Dentro no hay nada que corresponda a «{string.Join("」「",Lost)}», así que ese movimiento no se verá.",$"内部没有与“{string.Join("」「",Lost)}”对应的物体，因此该动作不会出现。",$"안에 ‘{string.Join("」「",Lost)}’에 해당하는 것이 없어 그 움직임은 나타나지 않습니다.");}
        return new(Text,Role,Note);
    }

    /// <summary>役の相手を外す。時間割のキーは残り、この演出では、だれも動かない。</summary>
    public static string Release(Document Scene,string PlayerId,string Role)=>SceneEditing.ChangeSequenceRole(Scene,PlayerId,Role,Releases:true,FromStart:null);

    /// <summary>始まった時の姿から動かすか、時間割に書いた値のまま動かすかを選ぶ。</summary>
    public static string SetStart(Document Scene,DccTimelineDocument Document,string PlayerId,string Role,bool FromStart){
        ArgumentNullException.ThrowIfNull(Scene);
        ArgumentNullException.ThrowIfNull(Document);
        if(FromStart){Remember(Document,Scene.Text,PlayerId,Role);}
        return SceneEditing.ChangeSequenceRole(Scene,PlayerId,Role,Releases:false,FromStart);
    }

    /// <summary>古い演出のファイルを今の形にする。キーの名前から分かった役を一覧に書き、手本の向きを覚える。キーは変えない。</summary>
    public static void Renew(DccTimelineDocument Document,string? SceneText,string? PlayerId){
        ArgumentNullException.ThrowIfNull(Document);
        DccTimelineRoles.Keep(Document,DccTimelineRoles.Of(Document));
        foreach(var Role in Document.Roles){Remember(Document,SceneText,PlayerId,Role.Name);}
    }

    /// <summary>位置のキーだけがある役に、手本の向きを覚えさせる。向きのキーがあれば 0 秒の向きが分かるので、覚えない。</summary>
    private static void Remember(DccTimelineDocument Document,string? SceneText,string? PlayerId,string Name){
        DccTimelineRoles.Keep(Document,[Name]);
        var Role=Document.Roles.First(Entry=>Entry.Name==Name);
        if(!DccTimelineRoles.HasKeys(Document,Name,"Position")||DccTimelineRoles.HasKeys(Document,Name,"Rotation")){
            Role.Turn=null;
            return;
        }
        // 始まった時の姿から動く相手は、手本ではない。
        if(Role.Turn!=null||SceneText==null||DccTimelineRoles.IsFromStart(SceneText,Name,"Rotation",PlayerId)){return;}
        Role.Turn=DccTimelineScene.ReadValue(SceneText,Name,"Rotation",PlayerId);
    }
}
