using AIGameEngine.Studio;

namespace AIGameEngine.Authoring.Tests;

public sealed class SceneEditHistoryTests{
    [Fact,Trait("Category","Unit")]public void RecordUndoRedoAndJump(){
        var History=new SceneEditHistory();
        Assert.False(History.CanUndo);
        Assert.False(History.CanRedo);

        // 同じ文字列は記録しない。
        Assert.False(History.Record("move","移動","変更なし","v0","v0","n1"));
        Assert.Empty(History.Entries);

        Assert.True(History.Record("move","SM_Cube を移動","R 0 → 1","v0","v1","n1","n1"));
        Assert.True(History.Record("rotate","SM_Cube を回転","U +15°","v1","v2","n1","n1"));
        Assert.True(History.Record("scale","SM_Cube を拡縮","全方向 2","v2","v3","n1","n1"));
        Assert.Equal(4,History.Entries.Count);
        Assert.Equal(3,History.Cursor);
        Assert.True(History.CanUndo);
        Assert.False(History.CanRedo);

        var Back1=History.Undo();
        Assert.Equal("v2",Back1!.Text);
        Assert.Equal(2,History.Cursor);
        Assert.True(History.CanRedo);

        // 任意のインデックス（初期状態 0）へジャンプ。
        var Base=History.JumpTo(0);
        Assert.Equal("v0",Base!.Text);
        Assert.Equal("file",Base.Icon);
        Assert.Equal(0,History.Cursor);
        Assert.False(History.CanUndo);
        Assert.True(History.CanRedo);

        // 2 番へジャンプ。
        var Step2=History.JumpTo(2);
        Assert.Equal("v2",Step2!.Text);
        Assert.Equal(2,History.Cursor);

        // 同じ位置・範囲外は null。
        Assert.Null(History.JumpTo(2));
        Assert.Null(History.JumpTo(-1));
        Assert.Null(History.JumpTo(99));

        // 途中から新規記録すると redo 分が切り捨てられる。
        Assert.True(History.Record("trash","SM_Cube を削除","ノード削除","v2","v2b","root","n1"));
        Assert.Equal(4,History.Entries.Count);
        Assert.Equal("v2b",History.Current!.Text);
        Assert.False(History.CanRedo);
    }

    [Fact,Trait("Category","Unit")]public void EnforcesMaxEntries(){
        var History=new SceneEditHistory();
        for(var I=1;I<=SceneEditHistory.MaxEntries+15;I++){
            History.Record("move",$"移動 {I}",$"{I}",$"v{I-1}",$"v{I}","n1");
        }
        Assert.Equal(SceneEditHistory.MaxEntries,History.Entries.Count);
        Assert.Equal(SceneEditHistory.MaxEntries-1,History.Cursor);
        Assert.Equal($"v{SceneEditHistory.MaxEntries+15}",History.Current!.Text);
    }
}
