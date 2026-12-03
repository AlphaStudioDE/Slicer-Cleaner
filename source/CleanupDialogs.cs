using System;
using System.Drawing;
using System.Windows.Forms;
namespace SlicerCleaner
{
    public interface ICleanupDialogs
    {
        string ChooseModelFolder(IWin32Window owner,bool simulation);
        string ChoosePresetFolder(IWin32Window owner,bool simulation,string error);
        bool Confirm(IWin32Window owner,string message,string title);
    }
    public sealed class CleanupDialogs:ICleanupDialogs
    {
        public string ChooseModelFolder(IWin32Window owner,bool simulation){
            return ChooseFolder(owner,simulation,false);
        }
        public string ChoosePresetFolder(IWin32Window owner,bool simulation,string error){
            MessageBox.Show(owner,"The Desktop profile backup could not be completed.\r\n\r\n"+error+"\r\n\r\nChoose another safe folder.","Profile backup",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return ChooseFolder(owner,simulation,true);
        }
        private static string ChooseFolder(IWin32Window owner,bool simulation,bool presets){
            if(simulation){
                using(Form dialog=new Form{Text=(presets?"Secure profiles":"Secure found models")+" — MEMORY ONLY",Size=new Size(670,220),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
                    Label label=new Label{Text="Choose a virtual safe folder. This simulation cannot access real folders.",Dock=DockStyle.Top,Height=45,Padding=new Padding(10)};
                    TextBox path=new TextBox{Text=VirtualStorage.Boundary+(presets?@"\SavedProfiles":@"\SavedModels"),Dock=DockStyle.Top};
                    FlowLayoutPanel buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=50,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(8)};
                    Button ok=new Button{Text="Use folder",DialogResult=DialogResult.OK,AutoSize=true},cancel=new Button{Text="Cancel",DialogResult=DialogResult.Cancel,AutoSize=true};buttons.Controls.Add(ok);buttons.Controls.Add(cancel);dialog.Controls.Add(path);dialog.Controls.Add(label);dialog.Controls.Add(buttons);dialog.AcceptButton=ok;dialog.CancelButton=cancel;
                    return dialog.ShowDialog(owner)==DialogResult.OK?path.Text:null;
                }
            }
            RuntimeIsolation.RequireProductionAccess();
            using(FolderBrowserDialog dialog=new FolderBrowserDialog{Description=(presets?"Save the profile backup.":"Secure found models and backups before cleanup.")+" Choose a permanent folder outside the slicer folders.",ShowNewFolderButton=true,SelectedPath=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)})return dialog.ShowDialog(owner)==DialogResult.OK?dialog.SelectedPath:null;
        }
        public bool Confirm(IWin32Window owner,string message,string title){return MessageBox.Show(owner,message,title,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;}
    }
}
