using System;
using System.Drawing;
using System.Windows.Forms;
namespace SlicerCleaner
{
    public interface ICleanupDialogs
    {
        string ChooseModelFolder(IWin32Window owner,bool simulation);
        bool Confirm(IWin32Window owner,string message,string title);
    }
    public sealed class CleanupDialogs:ICleanupDialogs
    {
        public string ChooseModelFolder(IWin32Window owner,bool simulation){
            if(simulation){
                using(Form dialog=new Form{Text="Secure found models — MEMORY ONLY",Size=new Size(670,220),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
                    Label label=new Label{Text="Choose a virtual safe folder. This simulation cannot access real folders.",Dock=DockStyle.Top,Height=45,Padding=new Padding(10)};
                    TextBox path=new TextBox{Text=VirtualStorage.Boundary+@"\SavedModels",Dock=DockStyle.Top};
                    FlowLayoutPanel buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=50,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(8)};
                    Button ok=new Button{Text="Use folder",DialogResult=DialogResult.OK,AutoSize=true},cancel=new Button{Text="Cancel",DialogResult=DialogResult.Cancel,AutoSize=true};buttons.Controls.Add(ok);buttons.Controls.Add(cancel);dialog.Controls.Add(path);dialog.Controls.Add(label);dialog.Controls.Add(buttons);dialog.AcceptButton=ok;dialog.CancelButton=cancel;
                    return dialog.ShowDialog(owner)==DialogResult.OK?path.Text:null;
                }
            }
            RuntimeIsolation.RequireProductionAccess();
            using(FolderBrowserDialog dialog=new FolderBrowserDialog{Description="Secure found models and backups before cleanup. Choose a permanent folder outside the slicer folders.",ShowNewFolderButton=true,SelectedPath=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)})return dialog.ShowDialog(owner)==DialogResult.OK?dialog.SelectedPath:null;
        }
        public bool Confirm(IWin32Window owner,string message,string title){return MessageBox.Show(owner,message,title,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;}
    }
}
