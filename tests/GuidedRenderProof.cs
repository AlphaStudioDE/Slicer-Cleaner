#if !ISOLATED_TESTS && !TESTER_BUILD
#error UI rendering must block native data/process/registry/task/reboot access.
#endif
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using SlicerCleaner;
internal static class GuidedProof
{
    private sealed class Context:SynchronizationContext{private readonly Control Anchor;public Context(Control c){Anchor=c;}public override SynchronizationContext CreateCopy(){return this;}public override void Post(SendOrPostCallback f,object state){Anchor.BeginInvoke(new Action(delegate{SetSynchronizationContext(this);f(state);}));}}
    private sealed class Dialogs:ICleanupDialogs{public int Folders,Confirmations;public string ChooseModelFolder(IWin32Window owner,bool simulation){if(!simulation)throw new Exception("Only RAM chooser permitted");Folders++;return VirtualStorage.Boundary+@"\ChosenModels";}public string ChoosePresetFolder(IWin32Window owner,bool simulation,string error){return ChooseModelFolder(owner,simulation);}public bool Confirm(IWin32Window owner,string message,string title){Confirmations++;return false;}}
    private static T Field<T>(MainForm f,string name){return (T)typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);}
    private static void Invoke(MainForm f,string name){SynchronizationContext.SetSynchronizationContext(new Context(f));typeof(MainForm).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,new object[0]);}
    private static void Assert(bool b,string m){if(!b)throw new Exception(m);}
    private static void Handles(Control c){GC.KeepAlive(c.Handle);foreach(Control child in c.Controls)Handles(child);}
    private static System.Collections.Generic.IEnumerable<Control> Walk(Control root){yield return root;foreach(Control child in root.Controls)foreach(Control nested in Walk(child))yield return nested;}
    private static void Pump(MainForm f){Stopwatch timer=Stopwatch.StartNew();do{Application.DoEvents();Thread.Sleep(3);}while(Field<bool>(f,"Busy")&&timer.ElapsedMilliseconds<20000);Application.DoEvents();Assert(!Field<bool>(f,"Busy"),"UI operation completed");}
    private static void Save(MainForm f,string name){Assert(!f.Visible,"no desktop window");f.PerformLayout();using(Bitmap b=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(b,new Rectangle(0,0,f.Width,f.Height));string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ui-proof");Directory.CreateDirectory(dir);using(Stream stream=new FileStream(Path.Combine(dir,name+".png"),FileMode.CreateNew,FileAccess.Write))b.Save(stream,ImageFormat.Png);}}
    private static void Select(MainForm f,string product){ListView list=Field<ListView>(f,"Found");foreach(ListViewItem row in list.Items)row.Selected=false;foreach(ListViewItem row in list.Items)if(((Installation)row.Tag).Product.Id==product){row.Selected=true;row.EnsureVisible();break;}}
    [STAThread] private static int Main(){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Control.CheckForIllegalCrossThreadCalls=true;
        try{Simulation s=new Simulation(true);foreach(string basis in new[]{"Local","LocalLow","ProgramData","Temp"})s.Storage.AddFile(Path.Combine(s.Inventory.Bases[basis],@"OrcaSlicer\Cache\preview.tmp"),"RAM preview cache");Dialogs dialogs=new Dialogs();using(MainForm f=new MainForm(s,dialogs)){
            Handles(f);SynchronizationContext.SetSynchronizationContext(new Context(f));PageDeck pages=Field<PageDeck>(f,"Tabs");
            Assert(pages.TabPages.Count==7&&pages.SelectedIndex==0,"four-step wizard plus result/catalog/activity");Assert(!Field<Button>(f,"NextButton").Enabled&&!Field<Button>(f,"CleanButton").Enabled,"no default selection or cleanup");Save(f,"01-inventory");
            int hoverIndex=13;foreach(WindowGlyphButton button in Walk(f).OfType<WindowGlyphButton>()){typeof(WindowGlyphButton).GetMethod("OnMouseEnter",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(button,new object[]{EventArgs.Empty});Save(f,(hoverIndex++).ToString("D2")+"-window-hover");typeof(WindowGlyphButton).GetMethod("OnMouseLeave",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(button,new object[]{EventArgs.Empty});}
            Select(f,"orca");Assert(Field<Button>(f,"NextButton").Enabled,"next after selecting a slicer");Invoke(f,"Next");Pump(f);Assert(pages.SelectedIndex==1&&Field<CleanupPlan>(f,"Plan")!=null,"next creates read-only review");foreach(ListViewItem row in Field<ListView>(f,"Roots").Items)Assert(row.Checked==((RootTarget)row.Tag).Enabled,"displayed root check matches plan");Save(f,"02-review");
            ListView reviewedFiles=Field<ListView>(f,"Files");
            FilterChoice fileFilter=Field<FilterChoice>(f,"Filter");
            Assert(reviewedFiles.Items.Count>0&&((PlanItem)reviewedFiles.Items[0].Tag).ModelGroup==ModelGroup.PossibleRecovery,"possible recovery appears first");
            fileFilter.SelectedIndex=3;
            Assert(reviewedFiles.Items.Count>0&&reviewedFiles.Items.Cast<ListViewItem>().All(row=>((PlanItem)row.Tag).ModelGroup==ModelGroup.PossibleRecovery),"possible recovery filter shows only recovery candidates");
            fileFilter.SelectedIndex=4;
            Assert(reviewedFiles.Items.Count==0,"unverified simulator resources do not appear in confirmed resources");
            fileFilter.SelectedIndex=0;
            f.Size=new Size(1060,760);f.PerformLayout();ListView locations=Field<ListView>(f,"Roots");Assert(locations.Items.Count>=5&&locations.GetItemRect(3).Bottom<=locations.ClientSize.Height,"at least four location rows visible in the compact window");Assert(reviewedFiles.Columns[2].Width>reviewedFiles.Columns[1].Width*2&&reviewedFiles.Columns.Cast<ColumnHeader>().Sum(c=>c.Width)<=reviewedFiles.ClientSize.Width,"compact review prioritizes filenames and fits all columns");Save(f,"04-small-review");f.Size=new Size(1380,920);
            CleanupPlan reviewed=Field<CleanupPlan>(f,"Plan");Field<CheckBox>(f,"Consent").Checked=true;Invoke(f,"Clean");Pump(f);Assert(!reviewed.Consumed&&s.Storage.RemovedFiles==0&&dialogs.Confirmations==0,"even forged early consent cannot clean from review");Field<CheckBox>(f,"Consent").Checked=false;
            Invoke(f,"Next");Pump(f);Assert(pages.SelectedIndex==2&&Field<CheckBox>(f,"SecureModels").Checked,"protect step defaults on");Assert(dialogs.Folders==0,"no folder dialog before protect step");Save(f,"10-protect-models");
            Label modelSummary=Field<Label>(f,"ModelSummary");
            Assert(modelSummary.ClientSize.Height>=TextRenderer.MeasureText(modelSummary.Text,modelSummary.Font).Height,"both safeguard counts fit on the protection page");
            Invoke(f,"Next");Pump(f);Assert(pages.SelectedIndex==3&&dialogs.Folders==1&&!Field<CheckBox>(f,"Consent").Checked,"next chooses folder, opens final summary, leaves consent unset");Assert(!Field<Button>(f,"CleanButton").Enabled&&!Field<Button>(f,"NextButton").Visible,"final action distinct from next");Save(f,"11-confirm");
            Field<CheckBox>(f,"Consent").Checked=true;Assert(Field<Button>(f,"CleanButton").Enabled,"final cleanup gate");HueSlider hue=Field<HueSlider>(f,"Hue");int count=reviewed.RemoveCount;hue.Value=280;Save(f,"07-hue-violet");hue.Value=25;Save(f,"08-hue-amber");hue.Value=110;Save(f,"09-hue-green");Assert(Field<CleanupPlan>(f,"Plan")==reviewed&&count==reviewed.RemoveCount&&Field<CheckBox>(f,"Consent").Checked&&!reviewed.Consumed,"appearance cannot change/execute review");hue.AccessibilityObject.Value="190";Assert(hue.Value==190&&hue.AccessibilityObject.Role==AccessibleRole.Slider,"accessible hue value");
            Invoke(f,"Back");Assert(pages.SelectedIndex==2&&!Field<CheckBox>(f,"Consent").Checked,"back clears final consent");Invoke(f,"Back");Assert(pages.SelectedIndex==1&&Field<CleanupPlan>(f,"Plan")==reviewed,"back retains review");Invoke(f,"Back");
            Select(f,"super");Invoke(f,"Next");Pump(f);Assert(pages.SelectedIndex==1&&Field<CleanupPlan>(f,"Plan").ManagedPackages.Count==1,"MSI wizard review");Save(f,"05-msi-review");Field<CheckBox>(f,"SharedData").Checked=false;Invoke(f,"Next");Pump(f);Assert(Field<CleanupPlan>(f,"Plan").Roots.Where(r=>r.Kind==RootKind.Data).All(r=>!r.Enabled),"unchecked data still excluded");Field<CheckBox>(f,"SharedData").Checked=true;
            Select(f,"qidi-print");Invoke(f,"Next");Pump(f);Assert(Field<CleanupPlan>(f,"Plan").ManagedPackages.Single().Kind==PackageKind.Msix,"MSIX wizard review");Save(f,"06-msix-review");
            pages.SelectedIndex=5;ListView catalog=Field<ListView>(f,"Products");foreach(ListViewItem row in catalog.Items)if(((Product)row.Tag).Id=="lychee"){row.Selected=true;row.EnsureVisible();}Save(f,"03-catalog");Assert(Field<TextBox>(f,"CatalogDetail").Text.Contains("Reference:"),"catalog reference details");pages.SelectedIndex=6;Invoke(f,"Back");Assert(pages.SelectedIndex==1,"utility view returns to last guided step");
            Assert(s.Storage.RemovedFiles==0&&s.Scope.PackageBackend.Calls==0&&dialogs.Confirmations==0,"preview navigation performs no cleanup/uninstall");
            Console.WriteLine("UI_PROOF_OK guided Back/Next/protect/confirm, hue/accessibility, MSI/MSIX; all data RAM-only; no desktop window shown");
        }return 0;}catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
