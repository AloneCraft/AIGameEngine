using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccUiShellSpec {
    private sealed class StubExternalGenerator:IExternalGenerator {
        public int CallCount { get; private set; }
        public string ProviderName=>"MockImageAI";

        public byte[] Generate(DccExternalGenerationRequest Request){
            this.CallCount++;
            return [10,20,30,40];
        }
    }

    [Fact,Trait("Category","Unit")]public void VisibleTools_ShowsOnlyToolsApplicableToCurrentSelection(){
        var Shell=new DccUiShellState();
        {
            //3D形状を選ぶと粘土・カーブ等が出て、ドット筆やピアノロールは表示されない
            Shell.Select(DccSelectionKind.Geometry3D);
            var Tools=Shell.GetVisibleTools();
            Assert.NotEmpty(Tools);
            Assert.All(Tools,static Tool=>Assert.Equal(DccSelectionKind.Geometry3D,Tool.Scope));
            Assert.Contains(Tools,static Tool=>Tool.Id=="geo.sculpt");
            Assert.DoesNotContain(Tools,static Tool=>Tool.Id=="pixel.brush");
            Assert.DoesNotContain(Tools,static Tool=>Tool.Id=="audio.piano-roll");
        }
        {
            //ドット絵を選ぶとドット筆が出て、3D粘土は消える
            Shell.Select(DccSelectionKind.Pixel2D);
            var Tools=Shell.GetVisibleTools();
            Assert.All(Tools,static Tool=>Assert.Equal(DccSelectionKind.Pixel2D,Tool.Scope));
            Assert.Contains(Tools,static Tool=>Tool.Id=="pixel.brush");
            Assert.DoesNotContain(Tools,static Tool=>Tool.Id=="geo.sculpt");
        }
    }

    [Fact,Trait("Category","Unit")]public void CommandsAndPalette_RejectsUnavailableToolsAndFindsAllByF1(){
        var Shell=new DccUiShellState();
        Shell.Select(DccSelectionKind.Audio);
        {
            //選択中の対象で使えるコマンドは成功し、使えないコマンドは理由付きで断る
            Assert.True(Shell.TryExecuteCommand("audio.piano-roll",out var OkError));
            Assert.Equal("",OkError);
            Assert.Equal("audio.piano-roll",Shell.ActiveToolId);
            Assert.False(Shell.TryExecuteCommand("geo.sculpt",out var BadError));
            Assert.NotEmpty(BadError);
        }
        {
            //F1検索パレットから全分野の操作を検索できる
            var Found=Shell.SearchPalette("粘土");
            Assert.Contains(Found,static Tool=>Tool.Id=="geo.sculpt");
        }
        {
            //タブはScene/Timeline/GraphCodeの3系統のみ
            Assert.Equal(3,Enum.GetValues<DccMainTab>().Length);
            Shell.SwitchTab(DccMainTab.Timeline);
            Assert.Equal(DccMainTab.Timeline,Shell.ActiveTab);
        }
    }

    [Fact,Trait("Category","Unit")]public void ExternalGeneratorGateway_RequiresExplicitApprovalAndRecordsProvenance(){
        var Generator=new StubExternalGenerator();
        var Now=new DateTimeOffset(2026,12,27,15,0,0,TimeSpan.Zero);
        {
            //未許可なら外部生成器を一切呼ばずに拒否する
            var Denied=new DccExternalGenerationRequest("MockImageAI","v2","old oak texture","CC-BY-4.0",0.05m,AuthorApproved:false);
            Assert.Throws<UnauthorizedAccessException>(()=>DccExternalGeneratorGateway.Run(Generator,Denied,Now));
            Assert.Equal(0,Generator.CallCount);
        }
        {
            //許可済みなら1回だけ呼び、来歴メタデータを完全に記録する
            var Approved=new DccExternalGenerationRequest("MockImageAI","v2","old oak texture","CC-BY-4.0",0.05m,AuthorApproved:true);
            var Output=DccExternalGeneratorGateway.Run(Generator,Approved,Now);
            Assert.Equal(1,Generator.CallCount);
            Assert.Equal([10,20,30,40],Output.Payload);
            Assert.Equal("MockImageAI",Output.Provenance.ProviderName);
            Assert.Equal("v2",Output.Provenance.ModelName);
            Assert.Equal("old oak texture",Output.Provenance.Prompt);
            Assert.Equal("CC-BY-4.0",Output.Provenance.LicenseTerms);
            Assert.Equal(Now,Output.Provenance.GeneratedAtUtc);
        }
    }
}
