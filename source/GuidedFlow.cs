using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace SlicerCleaner
{
    public sealed partial class MainForm
    {
        private const int ChoosePage=0,ReviewPage=1,ModelsPage=2,ConfirmPage=3,ResultPage=4,CatalogPage=5,ActivityPage=6;
        private Button BackButton,NextButton,ChooseFolderButton;
        private readonly Label StepCounter=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Tag="muted"};
        private readonly TextBox ModelDestinationBox=TextArea(),ConfirmationText=TextArea(),ResultText=TextArea();
        private readonly Label ModelSummary=new Label{Dock=DockStyle.Fill,AutoEllipsis=true,Tag="muted"};
        private readonly Label ResultTitle=new Label{Dock=DockStyle.Fill};
        private bool ProtectionReviewed;
        private string ModelDestination;
        private int LastGuidedPage;
        private bool ReviewReady{get{return Plan!=null&&!Plan.Consumed&&DateTime.UtcNow-Plan.CreatedUtc<=TimeSpan.FromMinutes(20)&&Plan.CreatedUtc<=DateTime.UtcNow.AddMinutes(1);}}
        private bool CanNavigate(int index){return !Busy&&(index==ChoosePage||ReviewReady&&(index==ReviewPage||index==ModelsPage||index==ConfirmPage&&ProtectionReviewed));}
        private void Navigate(int index){if(CanNavigate(index)){if(Tabs.SelectedIndex==ConfirmPage&&index!=ConfirmPage)Consent.Checked=false;if(index==ModelsPage)UpdateModelStep();if(index==ConfirmPage)UpdateConfirmation();Tabs.SelectedIndex=index;}}
        private Control BuildGuidedFooter(){
            TableLayoutPanel footer=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Padding=new Padding(0,8,0,0),Margin=new Padding(0),BackColor=Color.Transparent};
            footer.RowStyles.Add(new RowStyle(SizeType.Absolute,48));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,112));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,335));
            BackButton=Button("Back",delegate{Back();});BackButton.Anchor=AnchorStyles.Left|AnchorStyles.Top;footer.Controls.Add(BackButton,0,0);StepCounter.Font=UiFont(9);StepCounter.Dock=DockStyle.Fill;StepCounter.Margin=new Padding(0);footer.Controls.Add(StepCounter,1,0);
            FlowLayoutPanel actions=Flow();actions.FlowDirection=FlowDirection.RightToLeft;actions.WrapContents=false;actions.Padding=new Padding(0);NextButton=Button("Next",delegate{Next();});((SurfaceButton)NextButton).Role=ButtonRole.Primary;
            CleanButton=Button(Simulator==null?"Clean now":"Simulate cleanup",delegate{Clean();});((SurfaceButton)CleanButton).Role=ButtonRole.Danger;
            StopButton=Button("Stop",delegate{if(Cancellation!=null)Cancellation.Cancel();RefreshActions();});actions.Controls.AddRange(new Control[]{NextButton,CleanButton,StopButton});footer.Controls.Add(actions,2,0);return footer;
        }
        private void RefreshGuidedActions(){
            if(NextButton==null)return;int page=Math.Max(0,Tabs.SelectedIndex);
            for(int i=0;i<Navigation.Length;i++){Navigation[i].Enabled=CanNavigate(i);Navigation[i].Active=i==page||page==ResultPage&&i==ConfirmPage;Navigation[i].Invalidate();}
            BackButton.Visible=page!=ChoosePage;BackButton.Enabled=!Busy;BackButton.Text=page>=ResultPage?"Back to start":"Back";
            NextButton.Visible=page>=ChoosePage&&page<=ModelsPage;
            NextButton.Text=page==ChoosePage?"Next: review":page==ReviewPage?"Next: protect models":"Next: confirm";
            NextButton.Enabled=!Busy&&(page==ChoosePage?Selected!=null&&Selected.CanClean:ReviewReady);
            CleanButton.Visible=page==ConfirmPage;CleanButton.Enabled=CleanButton.Enabled&&page==ConfirmPage&&ProtectionReviewed;
            StopButton.Visible=Busy;StopButton.Text=Cancellation!=null&&Cancellation.IsCancellationRequested?"Stopping…":"Stop";
            StepCounter.Text=page<=ConfirmPage?"Step "+(page+1)+" of 4":page==ResultPage?"Cleanup result":"Your cleanup is kept while you explore";
            ChooseFolderButton.Enabled=!Busy&&ReviewReady&&SecureModels.Checked;
            AcceptButton=NextButton.Visible&&NextButton.Enabled?(IButtonControl)NextButton:null;
        }
        private void Back(){
            if(Busy)return;int page=Tabs.SelectedIndex;
            if(page>=CatalogPage){Tabs.SelectedIndex=LastGuidedPage;return;}
            if(page==ResultPage){Tabs.SelectedIndex=ChoosePage;Find();return;}
            if(page>ChoosePage){Consent.Checked=false;Tabs.SelectedIndex=page-1;}
        }
        private async void Next(){
            if(Busy)return;int page=Tabs.SelectedIndex;
            if(page==ChoosePage){if(Selected!=null&&Selected.CanClean)await ReviewCore();return;}
            if(!ReviewReady){Log("This review has expired or was used. Return to the first step and review again.");RefreshActions();return;}
            if(page==ReviewPage){UpdateModelStep();Tabs.SelectedIndex=ModelsPage;return;}
            if(page==ModelsPage){
                if(SecureModels.Checked&&String.IsNullOrWhiteSpace(ModelDestination)&&!PickModelDestination())return;
                ProtectionReviewed=true;Consent.Checked=false;UpdateConfirmation();Tabs.SelectedIndex=ConfirmPage;
            }
        }
        private bool PickModelDestination(){
            if(Busy||!ReviewReady||!SecureModels.Checked)return false;
            try{
                string destination=Dialogs.ChooseModelFolder(this,Simulator!=null);
                if(String.IsNullOrWhiteSpace(destination)){Log("Model folder selection cancelled. No files were copied, moved or cleaned.");return false;}
                destination=PathRules.Normalize(destination);Plan.Scope.AssertModelDestination(destination);
                if(Plan.Roots.Any(r=>PathRules.Within(destination,r.Path)))throw new IOException("Choose a safe folder outside all reviewed slicer locations.");
                ModelDestination=destination;ProtectionReviewed=false;Consent.Checked=false;UpdateModelStep();RefreshActions();return true;
            }catch(Exception ex){Log("The model folder could not be selected: "+ex.Message);return false;}
        }
        private void UpdateModelStep(){
            ModelDestinationBox.Text=String.IsNullOrWhiteSpace(ModelDestination)?"Choose a folder for your models and backups.":ModelDestination;
            ModelSummary.Text=Plan==null?"Review a slicer first.":ModelSorting.ReviewSummary(Plan);
        }
        private void UpdateConfirmation(){
            if(Plan==null)return;string protection=SecureModels.Checked?"FILES TO SECURE\r\n"+ModelSorting.ReviewSummary(Plan)+"\r\n\r\nArchive location:\r\n"+ModelDestination+"\r\n\r\nProjects, possible recovery files and confirmed slicer resources go into separate folders. Originals move only after their copies are checked.":"MODELS REMAIN PROTECTED\r\nRecognized models are kept or secured in recovery copies.";
            ConfirmationText.Text=Plan.Product.Name+"\r\n\r\n"+Plan.Roots.Count(r=>r.Enabled)+" selected location(s)\r\n"+Plan.RemoveCount+" reviewed non-model file(s) · "+Bytes(Plan.RemoveBytes)+"\r\n"+(CleanupWorkflow.Active(Plan).Length>0?CleanupWorkflow.Active(Plan).Length+" application(s) selected for removal\r\n\r\n":"\r\n")+protection+"\r\n\r\n"+(PresetArchive.Supported(Plan.Product)?PresetArchive.BackupNotice(Plan)+"\r\n\r\n":"")+"Settings, cache, databases, sessions and embedded projects in the selected locations will be permanently removed.\r\n"+(DeferredCleanup.HasPending(Plan)?"Some locations are busy. A separate restart approval may be offered after this attempt.\r\n":"")+"\r\n"+(Simulator!=null?"SIMULATION ONLY: all files, copies and removals exist in RAM.":"Select the consent checkbox, then Clean now. A final confirmation appears before any cleanup.");
        }
        private void BuildModelsTab(){
            TableLayoutPanel page=PageLayout(6,40,62,78,54,80,-1);
            page.Controls.Add(Info("Choose where to keep your models before cleanup."),0,0);
            page.Controls.Add(Card(SecureModels,14),0,1);page.Controls.Add(Card(ModelSummary,14),0,2);
            FlowLayoutPanel action=Flow();ChooseFolderButton=Button("Choose safe folder…",delegate{PickModelDestination();});((SurfaceButton)ChooseFolderButton).Role=ButtonRole.Primary;action.Controls.Add(ChooseFolderButton);page.Controls.Add(action,0,3);page.Controls.Add(Card(ModelDestinationBox,14),0,4);
            page.Controls.Add(Info("Choose a folder outside the slicer’s locations. Confirmed slicer resources will be saved separately."),0,5);AddTab("Protect models",page);
        }
        private void BuildConfirmationTab(){
            TableLayoutPanel page=PageLayout(3,45,-1,74);page.Controls.Add(Info("Check the summary, then approve cleanup when you are ready."),0,0);page.Controls.Add(Card(ConfirmationText,18),0,1);SurfaceCard consent=Card(Consent,16);consent.Tinted=true;page.Controls.Add(consent,0,2);AddTab("Confirm",page);
        }
        private void BuildResultTab(){
            TableLayoutPanel page=PageLayout(4,58,-1,54,56);ResultTitle.Font=UiFont(20,FontStyle.Bold);page.Controls.Add(ResultTitle,0,0);page.Controls.Add(Card(ResultText,18),0,1);
            FlowLayoutPanel actions=Flow();Button again=Button("Choose another slicer",delegate{if(Busy)return;Tabs.SelectedIndex=ChoosePage;Find();});Button activity=Button("View full activity",delegate{Tabs.SelectedIndex=ActivityPage;});actions.Controls.AddRange(new Control[]{again,activity});page.Controls.Add(actions,0,2);FlowLayoutPanel pending=Flow();pending.Controls.Add(CancelRestartButton);page.Controls.Add(pending,0,3);AddTab("Result",page);
        }
        private void ShowCleanupResult(CleanupResult result,Exception failure){
            if(failure!=null){ResultTitle.Text="Cleanup stopped";ResultText.Text=failure.Message+"\r\n\r\nRead the activity before retrying. Completed safe copies and recovery reports are retained."+(Plan!=null&&Plan.SavedModels!=null?"\r\n\r\nSecured model folder:\r\n"+Plan.SavedModels.Folder:"");}
            else{ResultTitle.Text=result.Cancelled?"Cleanup stopped safely":result.Failures>0?"Finished with items to review":Simulator!=null?"Simulation complete":"Cleanup complete";ResultText.Text=result.DeletedFiles+" file(s) removed\r\n"+result.DeletedFolders+" empty folder(s) removed\r\n"+(result.RemovedPackages>0?result.RemovedPackages+" application(s) removed\r\n":result.DeletedRegistrations>0?"Application cleanup completed\r\n":"")+ModelSorting.ArchiveSummary(result)+result.Failures+" issue(s) to review\r\n\r\n"+(result.ModelFolder==null?"":"Model archive:\r\n"+result.ModelFolder+"\r\n\r\n")+(result.RecoveryPath==null?"":"Additional recovery copies:\r\n"+result.RecoveryPath+"\r\n\r\n")+"Activity log:\r\n"+result.LogPath+"\r\n\r\n"+(Simulator!=null?"Your real files were not accessed. This result describes virtual RAM-only data.":"Open the activity for any files left in place or a separate restart request.");}
            if(Plan!=null&&Plan.SavedPresets!=null)ResultText.AppendText("\r\n\r\nProfile backup:\r\n"+Plan.SavedPresets.Folder);
            Tabs.SelectedIndex=ResultPage;Status.Text=failure!=null?"Read Activity for details.":result.Failures>0?"Some items need attention. Open Activity.":Simulator!=null?"Simulation finished. Your real files were untouched.":"Finished. Your models are protected.";
        }
    }
}
