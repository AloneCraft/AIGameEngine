using System.Globalization;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage {
    private int CoordinateDigits=StudioNumberFormat.DefaultDigits;
    private bool CoordinateSettingsReady;
    private string CoordinateSettingsPath=>Path.Combine(this.Options.Games,".studio-coordinate-digits");

    private void InitializeCoordinateDigits(){
        try{
            if(File.Exists(this.CoordinateSettingsPath)&&
                int.TryParse(File.ReadAllText(this.CoordinateSettingsPath).Trim(),NumberStyles.None,
                    CultureInfo.InvariantCulture,out var Saved)&&Saved is >=0 and <=StudioNumberFormat.MaxDigits){
                this.CoordinateDigits=Saved;
            }
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
            this.ShowError(Error);
        }
        this.CoordinateDigitsBox.ItemsSource=Enumerable.Range(0,StudioNumberFormat.MaxDigits+1).ToArray();
        this.CoordinateDigitsBox.SelectedIndex=this.CoordinateDigits;
        this.CoordinateSettingsReady=true;
    }

    private void CoordinateDigitsChanged(object Sender,SelectionChangedEventArgs Args){
        if(!this.CoordinateSettingsReady||((ComboBox)Sender).SelectedItem is not int Digits||Digits==this.CoordinateDigits){return;}
        try{
            this.FlushInspector();
            Directory.CreateDirectory(this.Options.Games);
            var Temporary=this.CoordinateSettingsPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(Temporary,Digits.ToString(CultureInfo.InvariantCulture));
                File.Move(Temporary,this.CoordinateSettingsPath,true);
            }finally{File.Delete(Temporary);}
            this.CoordinateDigits=Digits;
            if(this.ActiveNodeId!=null&&this.Current!=null&&IsScenePath(this.Current.Path)){
                this.NodeSelected(this.Nodes,Args);
            }
        }catch(Exception Error){
            this.CoordinateDigitsBox.SelectedIndex=this.CoordinateDigits;
            this.ShowError(Error);
        }
    }
}
