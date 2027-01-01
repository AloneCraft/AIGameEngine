using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>
/// 画面の定義（XAML）に 5 言語を並べて書いた文を、今の言語の分に替える。最初に 1 回たどって場所を覚えるので、後で部品が別の親へ移っても替えられる。
/// コードが後から別の文を入れた場所は、替えない。
/// </summary>
internal sealed partial class ScreenText{
    private sealed class Place(Func<string?> Read,Action<string> Write,string All){
        private string Shown=All;
        private readonly string Source=All;
        internal void Show(StudioLanguage Language){
            if(Read()!=this.Shown){return;}
            this.Shown=Language.Pick(this.Source);
            Write(this.Shown);
        }
    }
    private readonly List<Place> Places=[];
    private readonly HashSet<DependencyObject> Seen=[];

    internal void Show(StudioLanguage Language){
        foreach(var Item in this.Places){Item.Show(Language);}
    }

    /// <summary>窓のタブの名前。窓を並べ替えられるデスクトップ版だけにある。</summary>
    partial void CollectWindowTitle(DependencyObject Target);

    /// <summary>言語を途中で替えない画面で、1 回だけ今の言語にする。</summary>
    internal static void Apply(object? Root){
        var Made=new ScreenText();
        Made.Collect(Root);
        Made.Show(StudioLanguage.Of(StudioSettings.Language));
    }

    private void Keep(Func<string?> Read,Action<string> Write){
        if(Read() is {} Text&&Text.Contains('¦')){this.Places.Add(new(Read,Write,Text));}
    }

    internal void Collect(object? Item){
        if(Item is not DependencyObject Target||!this.Seen.Add(Target)){return;}
        // Label を替えると読み上げの名前も作り直されるので、先に覚える。
        if(Target is ContentControl){
            this.Keep(()=>Ui.GetLabel(Target),Text=>Ui.SetLabel(Target,Text));
            this.Keep(()=>Ui.GetNote(Target),Text=>Ui.SetNote(Target,Text));
        }
        this.Keep(()=>AutomationProperties.GetName(Target),Text=>AutomationProperties.SetName(Target,Text));
        this.Keep(()=>ToolTipService.GetToolTip(Target) as string,Text=>ToolTipService.SetToolTip(Target,Text));
        this.CollectWindowTitle(Target);
        switch(Target){
            case TextBlock Block:
                this.Keep(()=>Block.Text,Text=>Block.Text=Text);
                break;
            case TextBox Box:
                this.Keep(()=>Box.PlaceholderText,Text=>Box.PlaceholderText=Text);
                break;
            case Panel Several:
                foreach(var Child in Several.Children){this.Collect(Child);}
                break;
            case Border One:
                this.Collect(One.Child);
                break;
            case Viewbox Scaled:
                this.Collect(Scaled.Child);
                break;
            case ItemsControl List:
                foreach(var Child in List.Items){this.Collect(Child);}
                break;
            case UserControl Own:
                this.Collect(Own.Content);
                break;
            case ContentControl Holder:
                this.Keep(()=>Holder.Content as string,Text=>Holder.Content=Text);
                this.Collect(Holder.Content);
                break;
        }
    }
}
