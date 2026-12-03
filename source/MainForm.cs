using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace SlicerCleaner
{
    public sealed partial class MainForm : Form
    {
        private Simulation Simulator;
        private InventorySnapshot Inventory;
        private CleanupPlan Plan;
        private readonly ICleanupDialogs Dialogs;
        private IDeferredRuntime PendingRuntime;private string PendingJob;private Button CancelRestartButton;
        private readonly IDeferredRuntime InjectedRestartRuntime;
        private bool Busy, Populating;
        private readonly object LogGate=new object();
        private readonly System.Collections.Generic.Queue<string> LogQueue=new System.Collections.Generic.Queue<string>();
        private bool LogPosted;private int DroppedUiMessages;
        private CancellationTokenSource Cancellation;
        private readonly PageDeck Tabs = new PageDeck { Dock = DockStyle.Fill };
        private readonly HueSlider Hue = new HueSlider { Dock=DockStyle.Fill };
        private ThemePalette Palette=new ThemePalette(190);
        private readonly Label HueNumber=new Label {AutoSize=false,Margin=new Padding(0)};
        private readonly Label PageTitle=new Label {Dock=DockStyle.Fill,Text="Detected slicers",AutoEllipsis=true};
        private readonly Label PageCaption=new Label {Dock=DockStyle.Fill,Text="Find installed apps and the leftovers they leave behind.",AutoEllipsis=true,Tag="muted"};
        private readonly NavigationButton[] Navigation=new NavigationButton[4];
        private readonly System.Collections.Generic.List<Font> OwnedFonts=new System.Collections.Generic.List<Font>();
        private readonly ListView Found = List(new[] { "Slicer", "Location", "What was found" }, new[] { 265, 450, 430 });
        private readonly ListView Roots = List(new[] { "Location to clean", "Type", "Status" }, new[] { 510, 100, 490 });
        private readonly ListView Files = List(new[] { "Action", "Category", "File / folder", "Size" }, new[] { 85, 150, 500, 100 });
        private readonly ListView Products = List(new[] { "Slicer", "Type", "Cleanup" }, new[] { 320, 190, 430 });
        private readonly TextBox Detail = TextArea();
        private readonly TextBox CatalogDetail = TextArea();
        private readonly TextBox FileDetail = TextArea();
        private readonly TextBox Activity = TextArea();
        private readonly TextBox Search = new TextBox { Width = 270 };
        private readonly TextBox FileSearch = new TextBox { Width = 260 };
        private readonly FilterChoice Filter = new FilterChoice { Width = 128 };
        private readonly CheckBox IncludeApplications = new ChoiceToggle { Text = "Remove the application", AutoSize = true, Checked = true };
        private readonly CheckBox AllVersions = new ChoiceToggle { Text = "All versions", AutoSize = true, Checked = true };
        private readonly CheckBox SharedData = new ChoiceToggle { Text = "Settings, cache and leftovers", AutoSize = true, Checked = true };
        private readonly CheckBox Consent = new ChoiceToggle { Text = "I reviewed these locations. Remove their non-model data.", AutoSize = true };
        private readonly CheckBox SecureModels = new ChoiceToggle { Text = "Secure models and backups in a chosen folder before cleanup (recommended)", AutoSize = true, Checked = true };
        private readonly Label Status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0) };
        private readonly Label Totals = new Label { AutoSize = true, Padding = new Padding(4, 9, 0, 0) };
        private readonly Label FileCount = new Label { AutoSize = true, Padding = new Padding(4, 7, 0, 0) };
        private Button ConfirmedDataButton, FindButton, ReviewButton, CleanButton, StopButton, ExportButton, KeepButton, PortableButton, SettingsButton;
        private readonly ProgressBar Progress = new ProgressBar { Dock = DockStyle.Bottom, Height = 5, Style = ProgressBarStyle.Continuous };
        public MainForm(Simulation simulation,ICleanupDialogs dialogs=null,IDeferredRuntime restartRuntime=null)
        {
            SuspendLayout();
            Dialogs=dialogs??new CleanupDialogs();InjectedRestartRuntime=restartRuntime;
            Simulator = simulation; Inventory = simulation == null ? null : simulation.Inventory;
            SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            Text = simulation == null ? "Slicer Cleaner 2.6.2 RC3 — Windows" : "Slicer Cleaner Simulator 2.6.2 RC3 — MEMORY ONLY";
            AutoScaleMode = AutoScaleMode.None;Font = UiFont(9.5f);AutoScaleMode = AutoScaleMode.Dpi; MinimumSize = new Size(1060,760); Size = new Size(1380,920); StartPosition = FormStartPosition.CenterScreen;
            BuildShell();Rectangle available=Screen.FromControl(this).WorkingArea;Size=new Size(Math.Max(MinimumSize.Width,Math.Min(1380,available.Width-24)),Math.Max(MinimumSize.Height,Math.Min(920,available.Height-24)));Tabs.SelectedIndex=ChoosePage;
            Tabs.SelectedIndexChanged+=delegate{SelectPage(Tabs.SelectedIndex);};
            Hue.ValueChanged+=delegate{ApplyAppearance();};
            Disposed+=delegate{foreach(Font font in OwnedFonts)font.Dispose();OwnedFonts.Clear();};
            Found.DoubleClick+=delegate{if(!Busy&&Tabs.SelectedIndex==ChoosePage&&Selected!=null)Next();};
            Found.SelectedIndexChanged += delegate { if (!Populating) { InvalidatePlan(); ShowSelection(); } };
            IncludeApplications.CheckedChanged += delegate { InvalidatePlan(); };
            AllVersions.CheckedChanged += delegate { InvalidatePlan(); };
            SharedData.CheckedChanged += delegate { InvalidatePlan(); };
            Consent.CheckedChanged += delegate { RefreshActions(); };
            SecureModels.CheckedChanged += delegate { ProtectionReviewed=false;Consent.Checked=false;UpdatePlanView();UpdateModelStep();if(Tabs.SelectedIndex==ConfirmPage)Tabs.SelectedIndex=ModelsPage;RefreshActions(); };
            Roots.ItemCheck += delegate(object sender, ItemCheckEventArgs e) { if (Populating || Plan == null) return; if (Busy) { e.NewValue = e.CurrentValue; return; } ((RootTarget)Roots.Items[e.Index].Tag).Enabled = e.NewValue == CheckState.Checked; ProtectionReviewed=false;Consent.Checked = false; BeginInvoke(new Action(UpdatePlanView)); };
            Roots.SelectedIndexChanged += delegate { if (Roots.SelectedItems.Count > 0) { RootTarget root = (RootTarget)Roots.SelectedItems[0].Tag; FileDetail.Text = root.Path; } };
            Files.SelectedIndexChanged += delegate { if (Files.SelectedItems.Count > 0) { PlanItem item = (PlanItem)Files.SelectedItems[0].Tag; FileDetail.Text = item.Path; } };
            FormClosing += delegate(object sender, FormClosingEventArgs e) { if (Busy) { if (Cancellation != null) Cancellation.Cancel(); e.Cancel = true; Status.Text = "Stopping safely. Close again after the operation finishes."; } };
            if (simulation != null) PopulateInventory(); else Status.Text = "Choose Find slicers to begin.";
            PopulateCatalog(); ApplyAppearance();SelectPage(0);RefreshActions();AutoScaleDimensions=new SizeF(96,96);ResumeLayout(true);Shown+=delegate{FitAvailableScreen();};DpiChanged+=delegate{BeginInvoke(new Action(FitAvailableScreen));};
        }
        private void FitAvailableScreen(){Rectangle area=Screen.FromControl(this).WorkingArea;MaximizedBounds=area;int width=Math.Max(320,area.Width-24),height=Math.Max(320,area.Height-24);double scale=DeviceDpi/96.0;MinimumSize=new Size(Math.Min((int)Math.Round(1060*scale),width),Math.Min((int)Math.Round(760*scale),height));if(WindowState!=FormWindowState.Normal)return;Size=new Size(Math.Max(MinimumSize.Width,Math.Min(Width,width)),Math.Max(MinimumSize.Height,Math.Min(Height,height)));Location=new Point(area.Left+Math.Max(0,(area.Width-Width)/2),area.Top+Math.Max(0,(area.Height-Height)/2));}
        private Font UiFont(float size,FontStyle style=FontStyle.Regular){Font font=new Font("Segoe UI",size,style);OwnedFonts.Add(font);return font;}
        private void BuildShell(){
            TableLayoutPanel shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=new Padding(0),Padding=new Padding(0)};shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,226));shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            SidebarPanel sidebar=new SidebarPanel{Dock=DockStyle.Fill,Padding=new Padding(16,24,16,18),Margin=new Padding(0)};
            TableLayoutPanel rail=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=8,BackColor=Color.Transparent,Margin=new Padding(0)};
            rail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach(int height in new[]{100,22,320,-1,22,140,44,30})rail.RowStyles.Add(height<0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,height));
            rail.Controls.Add(new BrandMark{Dock=DockStyle.Fill},0,0);rail.Controls.Add(new Label{Text="WORKSPACE",Dock=DockStyle.Fill,Font=UiFont(8,FontStyle.Bold),Padding=new Padding(8,0,8,0),Margin=new Padding(0),Tag="muted"},0,1);
            TableLayoutPanel menu=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,BackColor=Color.Transparent,Margin=new Padding(0)};
            menu.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            string[] titles={"Choose a slicer","Review locations","Protect models","Confirm cleanup"},captions={"Find apps & leftovers","Check what will go","Choose a safe folder","Your final decision"};
            for(int i=0;i<4;i++){int page=i;menu.RowStyles.Add(new RowStyle(SizeType.Absolute,60));Navigation[i]=new NavigationButton{Text=titles[i],Caption=captions[i],Number=(i+1).ToString("D2"),Dock=DockStyle.Fill,Margin=new Padding(0,0,0,6)};Navigation[i].Click+=delegate{Navigate(page);};menu.Controls.Add(Navigation[i],0,i);}menu.RowStyles.Add(new RowStyle(SizeType.Absolute,70));CenteredButtonRow tools=new CenteredButtonRow{Dock=DockStyle.Fill,Margin=new Padding(0)};Button catalog=Button("Catalog",delegate{Tabs.SelectedIndex=CatalogPage;}),activity=Button("Activity",delegate{Tabs.SelectedIndex=ActivityPage;});catalog.Font=UiFont(8.5f);activity.Font=UiFont(8.5f);tools.Controls.AddRange(new Control[]{catalog,activity});menu.Controls.Add(tools,0,4);rail.Controls.Add(menu,0,2);
            rail.Controls.Add(new Label{Text="MAKE IT YOURS",Font=UiFont(8,FontStyle.Bold),Dock=DockStyle.Fill,Padding=new Padding(8,0,8,0),Margin=new Padding(0),Tag="muted"},0,4);
            TableLayoutPanel appearance=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=3,BackColor=Color.Transparent,Padding=new Padding(8,0,8,0),Margin=new Padding(0)};appearance.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,65));appearance.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,35));appearance.RowStyles.Add(new RowStyle(SizeType.Absolute,30));appearance.RowStyles.Add(new RowStyle(SizeType.Absolute,44));appearance.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
            appearance.Controls.Add(new Label{Text="Interface hue",Dock=DockStyle.Fill,Margin=new Padding(0),TextAlign=ContentAlignment.MiddleLeft},0,0);HueNumber.Dock=DockStyle.Fill;HueNumber.TextAlign=ContentAlignment.MiddleRight;appearance.Controls.Add(HueNumber,1,0);appearance.Controls.Add(Hue,0,1);appearance.SetColumnSpan(Hue,2);
            Button reset=Button("Reset hue",delegate{Hue.Value=190;});reset.Font=UiFont(8.5f);CenteredButtonRow resetRow=new CenteredButtonRow{Dock=DockStyle.Fill,Margin=new Padding(0)};resetRow.Controls.Add(reset);appearance.Controls.Add(resetRow,0,2);appearance.SetColumnSpan(resetRow,2);rail.Controls.Add(appearance,0,5);
            rail.Controls.Add(new Label{Text=Simulator==null?"ADMINISTRATOR EDITION\r\nReview before every cleanup":"MEMORY-ONLY SIMULATOR\r\nYour real files stay untouched",Dock=DockStyle.Fill,Font=UiFont(8.5f),Padding=new Padding(2,14,0,0),Tag="muted"},0,6);
            rail.Controls.Add(new Label{Text="Damian Brokowski\r\nAlphaStudioDE",AccessibleName="Original Slicer Cleaner author: Damian Brokowski (AlphaStudioDE)",Font=UiFont(7.7f),Dock=DockStyle.Fill,Tag="muted"},0,7);sidebar.Controls.Add(rail);shell.Controls.Add(sidebar,0,0);
            TableLayoutPanel workspace=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(24,20,24,10),Margin=new Padding(0),BackColor=Color.Transparent};workspace.RowStyles.Add(new RowStyle(SizeType.Absolute,76));workspace.RowStyles.Add(new RowStyle(SizeType.Percent,100));workspace.RowStyles.Add(new RowStyle(SizeType.Absolute,64));workspace.RowStyles.Add(new RowStyle(SizeType.Absolute,34));
            TableLayoutPanel heading=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,BackColor=Color.Transparent,Margin=new Padding(0)};heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,224));heading.RowStyles.Add(new RowStyle(SizeType.Absolute,38));heading.RowStyles.Add(new RowStyle(SizeType.Absolute,25));PageTitle.Font=UiFont(22,FontStyle.Bold);PageCaption.Font=UiFont(9);heading.Controls.Add(PageTitle,0,0);heading.Controls.Add(PageCaption,0,1);
            SurfaceCard summary=new SurfaceCard{Dock=DockStyle.Fill,Padding=new Padding(12,10,12,5),Margin=new Padding(8,0,0,10),Tinted=true};Label badge=new Label{Text=Simulator==null?"MODELS PROTECTED":"MEMORY ONLY",Font=UiFont(10,FontStyle.Bold),Dock=DockStyle.Top,Height=23,Tag="accent"};summary.Controls.Add(new Label{Text="Choose · Review · Protect · Clean",Dock=DockStyle.Bottom,Height=19,Font=UiFont(8.5f),Tag="muted"});summary.Controls.Add(badge);heading.Controls.Add(summary,1,0);heading.SetRowSpan(summary,2);workspace.Controls.Add(heading,0,0);
            FindButton=Button(Simulator==null?"Find slicers":"Reset virtual samples",delegate{Find();});((SurfaceButton)FindButton).Role=ButtonRole.Primary;ReviewButton=Button("Refresh review",delegate{Review();});
            BuildInventoryTab();BuildReviewTab();BuildModelsTab();BuildConfirmationTab();BuildResultTab();BuildCatalogTab();AddTab("Activity / audit",Card(Activity));workspace.Controls.Add(Tabs,0,1);workspace.Controls.Add(BuildGuidedFooter(),0,2);Status.Padding=new Padding(0,6,0,0);Status.Font=UiFont(8.5f);workspace.Controls.Add(Status,0,3);shell.Controls.Add(workspace,1,0);BuildWindow(shell);
        }
        private void SelectPage(int index){
            if(index<0||index>ActivityPage)return;string[] titles={"Choose a slicer","Review locations","Protect your models","Ready for cleanup?","Your cleanup result","Slicer catalog","Activity & audit"},captions={"Step 1 · Find a slicer, select it, then choose Next.","Step 2 · Check locations and files. Next keeps your choices.","Step 3 · Choose where your models and backups will be secured.","Step 4 · Check the summary and approve the final action.","See what was removed, secured or left for review.","Automatic policies for desktop slicers, past and present.","A detailed record of your current session."};PageTitle.Text=titles[index];PageCaption.Text=captions[index];if(index<=ResultPage)LastGuidedPage=index;RefreshActions();
        }
        private static bool OnSidebar(Control control){for(Control p=control;p!=null;p=p.Parent)if(p is SidebarPanel)return true;return false;}
        private void ApplyAppearance(){Palette=new ThemePalette(Hue.Value,SystemInformation.HighContrast);HueNumber.Text=Hue.Value+"°";BackColor=Palette.Page;ApplyAppearanceTo(this);foreach(Panel page in Tabs.TabPages)if(page.Parent==null)ApplyAppearanceTo(page);}
        private void ApplyAppearanceTo(Control control){
            IThemed themed=control as IThemed;if(themed!=null)themed.ApplyTheme(Palette);
            if(control is Panel&&!(control is SurfaceCard)&&!(control is SidebarPanel)&&!(control is SearchField))control.BackColor=OnSidebar(control)?Palette.Sidebar:control.Parent is SurfaceCard?control.Parent.BackColor:Palette.Page;
            if(control is Button||control is ChoiceToggle){Control parent=control.Parent;while(parent!=null&&parent.BackColor.A==0)parent=parent.Parent;control.BackColor=parent==null?Palette.Page:parent.BackColor;}
            if(control==Search||control==FileSearch)control.Margin=new Padding(0,8,8,0);
            Label label=control as Label;if(label!=null){label.BackColor=Color.Transparent;bool sidebar=OnSidebar(label);label.ForeColor=sidebar?(Palette.HighContrast?SystemColors.ControlText:(string)label.Tag=="muted"?Color.FromArgb(174,196,210):Color.White):(string)label.Tag=="accent"?Palette.Accent:(string)label.Tag=="muted"?Palette.Muted:Palette.Text;}
            TextBox box=control as TextBox;if(box!=null){box.BackColor=Palette.Surface;box.ForeColor=Palette.Text;box.BorderStyle=box.ReadOnly||box.Parent is SearchField?BorderStyle.None:BorderStyle.FixedSingle;}
            ComboBox combo=control as ComboBox;if(combo!=null){combo.BackColor=Palette.Surface;combo.ForeColor=Palette.Text;combo.FlatStyle=FlatStyle.Flat;}
            foreach(Control child in control.Controls)ApplyAppearanceTo(child);control.Invalidate();
        }
        private static TextBox TextArea(){return new QuietTextBox{Dock=DockStyle.Fill,Margin=new Padding(0)};}
        private static FlowLayoutPanel Flow(){return new FlowLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(0,4,0,0),Margin=new Padding(0),WrapContents=true,AutoScroll=true,BackColor=Color.Transparent};}
        private static ListView List(string[] columns,int[] widths){ListView list=new ReviewList{Dock=DockStyle.Fill,MultiSelect=false,Margin=new Padding(0)};for(int i=0;i<columns.Length;i++)list.Columns.Add(columns[i],widths[i]);return list;}
        private static Button Button(string text,EventHandler click){Button button=new SurfaceButton{Text=text};button.Click+=click;return button;}
        private static SurfaceCard Card(Control content,int padding=10){SurfaceCard card=new SurfaceCard{Dock=DockStyle.Fill,Padding=new Padding(padding),Margin=new Padding(0,0,0,8)};content.Dock=DockStyle.Fill;card.Controls.Add(content);return card;}
        private void AddTab(string name,Control content){Panel page=new Panel{Name=name,Padding=new Padding(0),Margin=new Padding(0),BackColor=Palette.Page};page.Controls.Add(content);Tabs.AddPage(page);}
        private TableLayoutPanel PageLayout(int rows,params int[] heights){TableLayoutPanel l=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=rows,Margin=new Padding(0),BackColor=Color.Transparent};l.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));for(int i=0;i<rows;i++)l.RowStyles.Add(heights[i]<0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,heights[i]));return l;}
        private Label Info(string text){return new Label{Text=text,Dock=DockStyle.Fill,AutoEllipsis=true,Tag="muted",Font=UiFont(9),Padding=new Padding(1,1,0,0)};}
        private void BuildInventoryTab(){
            TableLayoutPanel l=PageLayout(4,46,-1,54,60);FlowLayoutPanel search=Flow();search.Controls.Add(FindButton);l.Controls.Add(search,0,0);l.Controls.Add(Card(Found,8),0,1);
            FlowLayoutPanel choices=Flow();choices.Padding=new Padding(0);choices.Controls.AddRange(new Control[]{AllVersions,SharedData,IncludeApplications});l.Controls.Add(Card(choices,8),0,2);
            PortableButton=Button("Add app / data folder…",delegate{AddPortable();});ConfirmedDataButton=Button("Add confirmed residue folder…",delegate{AddConfirmedData();});SettingsButton=Button("Windows Installed apps",delegate{OpenSettings();});CancelRestartButton=Button("Cancel queued restart",delegate{CancelQueuedRestart();});search.Controls.Add(SettingsButton);l.Controls.Add(Card(Detail,10),0,3);AddTab("Choose a slicer",l);
        }
        private void BuildReviewTab(){
            Roots.CheckBoxes=true;Files.MultiSelect=true;
            TableLayoutPanel l=PageLayout(3,-1,0,34);
            SplitContainer lists=new SplitContainer{Size=new Size(900,580),Dock=DockStyle.Fill,Orientation=Orientation.Horizontal,SplitterWidth=9,Panel1MinSize=160,Panel2MinSize=160,SplitterDistance=210,FixedPanel=FixedPanel.Panel1,Margin=new Padding(0),BackColor=Color.Transparent,AccessibleName="Resize locations and files lists"};
            lists.Paint+=delegate(object sender,PaintEventArgs e){Rectangle bar=lists.SplitterRectangle;using(Pen pen=new Pen(Palette.Muted,2)){int x=bar.Left+bar.Width/2;e.Graphics.DrawLine(pen,x-18,bar.Top+bar.Height/2,x+18,bar.Top+bar.Height/2);}};
            lists.Panel1.Controls.Add(Card(Roots,7));
            TableLayoutPanel fileSection=PageLayout(2,48,-1);
            FlowLayoutPanel filterbar=Flow();filterbar.WrapContents=false;Filter.Width=172;FileSearch.Width=160;Filter.Items.AddRange(new string[]{"All items","Remove","Projects and backups","Possible recovery","Slicer resources","Other kept files"});Filter.SelectedIndex=0;filterbar.Controls.Add(new Label{Text="View",AutoSize=true,Padding=new Padding(0,8,6,0),Tag="muted"});filterbar.Controls.Add(Filter);filterbar.Controls.Add(new Label{Text="Search",AutoSize=true,Padding=new Padding(7,8,3,0),Tag="muted"});filterbar.Controls.Add(new SearchField(FileSearch,"Search reviewed files"));KeepButton=Button("Keep selected",delegate{KeepSelected();});ExportButton=Button("Export CSV…",delegate{Export();});filterbar.Controls.AddRange(new Control[]{KeepButton,ExportButton});fileSection.Controls.Add(filterbar,0,0);Filter.SelectedIndexChanged+=delegate{PopulateFiles();};FileSearch.TextChanged+=delegate{PopulateFiles();};fileSection.Controls.Add(Card(Files,7),0,1);lists.Panel2.Controls.Add(fileSection);l.Controls.Add(lists,0,0);
            FileDetail.Multiline=false;FileDetail.TextChanged+=delegate{l.RowStyles[1].Height=FileDetail.TextLength==0?0:30;};FileDetail.Font=UiFont(8.5f);FileDetail.WordWrap=false;FileDetail.Height=26;l.Controls.Add(Card(FileDetail,6),0,1);
            TableLayoutPanel summary=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=new Padding(0),BackColor=Color.Transparent};summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,72));summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,28));Totals.Font=UiFont(8.5f,FontStyle.Bold);Totals.Padding=new Padding(0,6,0,0);Totals.AutoSize=false;Totals.Dock=DockStyle.Fill;Totals.AutoEllipsis=true;FileCount.AutoSize=false;FileCount.Dock=DockStyle.Fill;FileCount.Font=UiFont(8.5f);FileCount.Tag="muted";FileCount.TextAlign=ContentAlignment.MiddleRight;FileCount.Padding=new Padding(0);summary.Controls.Add(Totals,0,0);summary.Controls.Add(FileCount,1,0);l.Controls.Add(summary,0,2);AddTab("Review cleanup",l);
        }
        private void BuildCatalogTab(){
            TableLayoutPanel l=PageLayout(4,43,42,-1,105);FlowLayoutPanel bar=Flow();bar.Controls.Add(new Label{Text="Search the catalog",AutoSize=true,Padding=new Padding(0,5,10,0),Tag="muted"});bar.Controls.Add(new SearchField(Search,"Search slicer catalog"));l.Controls.Add(bar,0,0);l.Controls.Add(Info(Catalog.All.Count()+" slicers and related tools. Search by name to see the available cleanup options."),0,1);l.Controls.Add(Card(Products,8),0,2);l.Controls.Add(Card(CatalogDetail,10),0,3);
            Search.TextChanged+=delegate{PopulateCatalog();};Products.SelectedIndexChanged+=delegate{if(Products.SelectedItems.Count>0){Product p=(Product)Products.SelectedItems[0].Tag;CatalogDetail.Text=p.Name+"\r\n"+(p.CanClean?"Application files and leftovers can be reviewed before cleanup.":"This tool has no local application to uninstall.")+"\r\nReference: "+p.Source;RefreshActions();}};AddTab("Slicer catalog",l);
        }
        private Installation Selected { get { return Found.SelectedItems.Count == 1 ? (Installation)Found.SelectedItems[0].Tag : null; } }
        private void RefreshActions()
        {
            FindButton.Enabled = !Busy; ReviewButton.Enabled = !Busy && Selected != null && Selected.CanClean;
            CleanButton.Enabled = !Busy && ReviewReady && (Plan.RemoveCount > 0 || CleanupWorkflow.Active(Plan).Length>0 || SecureModels.Checked&&ModelArchive.Count(Plan)>0 || DeferredCleanup.HasPending(Plan)) && Consent.Checked;
            SecureModels.Enabled=!Busy;CancelRestartButton.Enabled=!Busy&&PendingRuntime!=null&&PendingJob!=null;CancelRestartButton.Visible=PendingRuntime!=null&&PendingJob!=null;
            StopButton.Enabled = Busy; ExportButton.Enabled = !Busy && Plan != null; KeepButton.Enabled = !Busy && Plan != null;
            IncludeApplications.Enabled = !Busy&&Selected!=null&&!Selected.DataOnly; ConfirmedDataButton.Enabled = !Busy && Simulator == null && (Selected != null && Selected.Product.CanClean || Products.SelectedItems.Count == 1 && ((Product)Products.SelectedItems[0].Tag).CanClean); AllVersions.Enabled = !Busy; SharedData.Enabled = !Busy; Consent.Enabled = !Busy && Plan != null && !Plan.Consumed;
            Found.Enabled = !Busy; Roots.Enabled = !Busy; PortableButton.Enabled = !Busy && (Selected != null && Selected.Product.CanClean || Products.SelectedItems.Count == 1 && ((Product)Products.SelectedItems[0].Tag).CanClean);
            SettingsButton.Enabled = !Busy && Simulator == null; Progress.Style = Busy ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;RefreshGuidedActions();
        }
        private void InvalidatePlan() { if (Busy) return; Plan = null; ProtectionReviewed=false;ModelDestination=null;Consent.Checked = false;UpdateModelStep();if(Tabs.TabPages.Count>0&&Tabs.SelectedIndex<=ResultPage)Tabs.SelectedIndex=ChoosePage;Roots.Items.Clear(); Files.Items.Clear(); FileDetail.Clear(); Totals.Text = "Review the selected product to generate a new plan."; FileCount.Text = ""; RefreshActions(); }
        private void ShowSelection(){Installation i=Selected;if(i!=null)IncludeApplications.Checked=!i.DataOnly&&!(i.Registration!=null&&i.Registration.ManagedPackage&&i.Package==null);Detail.Text=i==null?"Select a slicer, then choose Next.":i.Product.Name+" · "+(i.DataOnly?"Leftover data":i.Package!=null?"Application and leftovers":"Application and leftovers")+"\r\n"+(i.InstallPath??i.CustomDataPath??i.OrphanFamilyPath??"Known settings and cache locations");RefreshActions();}
        private static string RootType(RootTarget root){return root.Kind==RootKind.Installation?"Application":root.Kind==RootKind.ManagedPayload?"Application":root.Kind==RootKind.Shortcut?"Shortcut":root.Kind==RootKind.Temporary?"Temporary files":"Settings / cache";}
        private static string RootStatus(RootTarget root){return !root.Enabled?"Excluded":root.Complete?"Ready":root.RetryAfterRestart?"Busy":"Needs review";}
        private void PopulateInventory()
        {
            Populating = true; Found.Items.Clear();
            if (Inventory != null) foreach (Installation i in Inventory.Installations.OrderBy(x => x.Product.Name).ThenBy(x => x.InstallPath))
            { ListViewItem row = new ListViewItem(i.Registration == null ? i.Product.Name + (i.DataOnly ? " (data only)" : " (portable)") : i.Registration.DisplayName) { Tag = i }; row.SubItems.Add(i.InstallPath ?? i.CustomDataPath ?? "Automatically discovered product data"); row.SubItems.Add(i.DataOnly?"Leftover data":i.Registration!=null&&i.Registration.ManagedPackage&&i.Package==null?"Data cleanup available":i.CanClean?"Application + leftovers":"Information only"); if (!i.CanClean) row.ForeColor = Color.FromArgb(136, 72, 21); Found.Items.Add(row); }
            Populating = false; Status.Text = Found.Items.Count + " entries. Select a product to review. " + (Simulator == null ? "Inventory is read-only." : "All entries and operations are virtual; no disk/registry access.");
            if (Inventory != null) foreach (string note in Inventory.Notes) Log(note); ShowSelection();
        }
        private void PopulateCatalog()
        { Products.Items.Clear(); foreach (Product p in Catalog.All.Where(p => (p.Name + " " + p.Category + " " + p.Coverage).IndexOf(Search.Text, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(p => p.Name)) { ListViewItem row = new ListViewItem(p.Name) { Tag = p }; row.SubItems.Add(p.Category=="Web / embedded"?"Online / integrated":p.Category);row.SubItems.Add(p.CanClean?"Automatic cleanup":"Information only"); Products.Items.Add(row); } }
        private void Log(string message){
            if(IsDisposed||Disposing)return;
            if(!InvokeRequired){AppendActivity(message);return;}
            lock(LogGate){if(LogQueue.Count>=512){LogQueue.Dequeue();DroppedUiMessages++;}LogQueue.Enqueue(message);if(LogPosted)return;LogPosted=true;}
            try{BeginInvoke(new Action(DrainActivity));}catch(InvalidOperationException){lock(LogGate){LogPosted=false;LogQueue.Clear();}}
        }
        private void DrainActivity(){
            string[] messages;int dropped;lock(LogGate){messages=LogQueue.ToArray();LogQueue.Clear();dropped=DroppedUiMessages;DroppedUiMessages=0;LogPosted=false;}
            if(IsDisposed||Disposing)return;
            if(dropped>0)AppendActivity(dropped+" additional entries are in the full activity log.");
            if(messages.Length>0)AppendActivity(String.Join("\r\n",messages));
        }
        private void AppendActivity(string message){if(Activity.TextLength>150000)Activity.Text=Activity.Text.Substring(Activity.TextLength-100000);Activity.AppendText(message+"\r\n");Status.Text=message.Substring(Math.Max(0,message.LastIndexOf('\n')+1));}
        private void BeginWork() { Busy = true; Cancellation = new CancellationTokenSource(); RefreshActions(); }
        private void EndWork() { Busy = false; Cancellation.Dispose(); Cancellation = null; RefreshActions(); }
        private async void Find()
        {
            InvalidatePlan(); Found.Items.Clear(); Inventory = null; BeginWork();
            try { if (Simulator != null) { Simulator = new Simulation(true); Inventory = Simulator.Inventory; } else Inventory = await Task.Run(() => Discovery.ReadInventory(Cancellation.Token)); PopulateInventory();Status.Text=Inventory.Installations.Count+" slicer(s) and leftover entries found. Select one and choose Next."; }
            catch (OperationCanceledException) { Log("Discovery cancelled. Generate a fresh inventory before cleaning."); Inventory = null; Found.Items.Clear(); }
            catch (Exception ex) { Log("Discovery failed: " + ex.Message); }
            finally { EndWork(); }
        }
        private async void Review(){await ReviewCore();}
        private async Task ReviewCore()
        {
            Installation selected = Selected; if (selected == null) return; InvalidatePlan(); BeginWork();
            try
            {
                Installation[] choices = AllVersions.Checked ? Inventory.Installations.Where(i => i.Product == selected.Product).ToArray() : new[] { selected };
                bool shared = SharedData.Checked; if (shared) choices = choices.Concat(Inventory.Installations.Where(i => i.Product == selected.Product && i.DataOnly)).Distinct().ToArray(); bool applications = IncludeApplications.Checked; ExecutionScope scope = Simulator == null ? (ExecutionScope)new WindowsExecutionScope(selected.Product) : Simulator.Scope;
                Plan = await Task.Run(() =>
                {
                    CleanupPlan review = CleanupWorkflow.Build(Inventory, choices, shared, scope, Cancellation.Token, Log, applications);
                    ModelSorting.ClassifyReview(review, Cancellation.Token);
                    return review;
                });
                Tabs.SelectedIndex=ReviewPage;
                Populating = true; Roots.Items.Clear(); foreach (RootTarget root in Plan.Roots) { ListViewItem row = new ListViewItem(root.Path) { Tag = root, Checked = root.Enabled }; row.SubItems.Add(RootType(root));row.SubItems.Add(RootStatus(root)); Roots.Items.Add(row); } Populating = false;
                Consent.Checked = false; UpdatePlanView(); Tabs.SelectedIndex = ReviewPage; foreach (string note in Plan.Notes) Log(note);foreach(RootTarget location in Plan.Roots)Log("LOCATION "+location.Path+" | "+location.Kind+" | "+location.Evidence); Status.Text = "Review ready: " + Plan.Product.Name + ". Check locations/files, then confirm only if the plan is correct.";
            }
            catch (OperationCanceledException) { Plan = null; Log("Review cancelled; no cleanup plan is available."); }
            catch (Exception ex) { Plan = null; Log("Review blocked: " + ex.Message); Detail.Text="Review could not be completed: "+ex.Message+"\r\nAdjust the selection/options and try Next again.";Tabs.SelectedIndex=ChoosePage; }
            finally { EndWork(); }
        }
        private void UpdatePlanView(){if(Plan==null)return;Totals.Text=Plan.Product.Name+" · "+Plan.RemoveCount+" files / "+Bytes(Plan.RemoveBytes)+" · "+(CleanupWorkflow.Active(Plan).Length>0?CleanupWorkflow.Active(Plan).Length+" apps · ":"")+ModelArchive.Count(Plan)+" protected files";foreach(ListViewItem row in Roots.Items){RootTarget root=(RootTarget)row.Tag;if(row.SubItems.Count>2)row.SubItems[2].Text=RootStatus(root);}PopulateFiles();RefreshActions();}
        private bool MatchesFileFilter(PlanItem item)
        {
            switch (Filter.SelectedIndex)
            {
                case 1: return item.Eligible;
                case 2: return item.ModelGroup == ModelGroup.ProjectOrBackup || item.ModelGroup == ModelGroup.PossibleRecovery;
                case 3: return item.ModelGroup == ModelGroup.PossibleRecovery;
                case 4: return item.ModelGroup == ModelGroup.BundledResource;
                case 5: return !item.Eligible && item.ModelGroup == ModelGroup.Other;
                default: return true;
            }
        }
        private void PopulateFiles()
        {
            Files.Items.Clear(); if (Plan == null) return; int matching = 0;
            foreach (PlanItem i in Plan.Items.OrderBy(ModelSorting.ReviewOrder))
            {
                string category = ModelSorting.Label(i.ModelGroup);
                if (!MatchesFileFilter(i) || (i.Path + " " + i.Reason + " " + category).IndexOf(FileSearch.Text, StringComparison.OrdinalIgnoreCase) < 0) continue; matching++;
                if (Files.Items.Count >= 500) continue;
                string relative = i.Root.SingleFile ? Path.GetFileName(i.Path) : i.Path.Substring(i.Root.Path.Length).TrimStart('\\');
                bool secure=SecureModels.Checked&&i.Root.Enabled&&ModelArchive.IsModel(i);
                ListViewItem row = new ListViewItem(i.Eligible ? "REMOVE" : secure?"SECURE":"KEEP") { Tag = i, ForeColor = i.Eligible ? Color.FromArgb(145, 42, 37) : Color.FromArgb(35, 95, 75) }; row.SubItems.Add(category); row.SubItems.Add(relative); row.SubItems.Add(i.Stamp == null ? "—" : Bytes(i.Bytes)); Files.Items.Add(row);
            }
            FileCount.Text = Files.Items.Count==matching?matching+" items":Files.Items.Count+" of "+matching+" · export CSV for all";
        }
        private void KeepSelected() { if (Plan == null || Busy) return; foreach (ListViewItem row in Files.SelectedItems) { PlanItem i = (PlanItem)row.Tag; i.Remove = false; i.Reason = "Kept by user"; } Consent.Checked = false; UpdatePlanView(); }
        private async void Clean()
        {
            if(Busy)return;
            if(!ReviewReady){ProtectionReviewed=false;Consent.Checked=false;Tabs.SelectedIndex=ChoosePage;Log("This review has expired or was used. Select the slicer and choose Next to review again.");RefreshActions();return;}
            if (!ProtectionReviewed || Tabs.SelectedIndex!=ConfirmPage || !Consent.Checked) return;
            bool secure=SecureModels.Checked;string destination=secure?ModelDestination:null;
            try {
            if(secure&&String.IsNullOrWhiteSpace(destination)){ProtectionReviewed=false;Tabs.SelectedIndex=ModelsPage;Log("Choose a safe model folder before continuing.");return;}
            if (!Dialogs.Confirm(this, (Simulator == null ? "Remove" : "Simulate removing") + " " + Plan.RemoveCount + " reviewed files for " + Plan.Product.Name + "?\r\n\r\n"+(secure?"Secure models and backups in: "+destination+". Models are copied and checked before cleanup starts.\r\n\r\n":"Model relocation is off. Recognized model filenames remain protected.\r\n\r\n")+"Settings, cache and cached projects in the selected locations will be removed. Windows may run the application’s uninstall actions.\r\n\r\n" + (Simulator == null ? "This cannot be undone by this program." : "This changes memory only; real files and registry cannot be accessed by this build."), "Confirm " + Plan.Product.Name)) return;
            }catch(Exception ex){Log("Folder selection/confirmation failed; no operation started: "+ex.Message);return;}
            DeferredJob continuation=null;
            try {continuation=DeferredCleanup.Capture(Plan,secure,destination);}catch(Exception ex){Log("Automatic restart continuation unavailable: "+ex.Message);}
            BeginWork(); Consent.Checked = false;bool offerRestart=false;
            try{
            try { await SecurePresetsBeforeCleanup(Cancellation.Token); }
            catch(Exception ex) { ShowCleanupResult(null,new IOException("Cleanup cancelled before any removal. Profile backup: "+ex.Message+" Correct the problem and try again.",ex));Log("Profile backup stopped cleanup: "+ex.Message);return; }
            try
            {
                string log = Simulator != null ? VirtualStorage.Boundary + @"\Reports\cleanup-" + Guid.NewGuid().ToString("N") + ".log" : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"SlicerCleaner\Logs\cleanup-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".log");
                CleanupResult result = await Task.Run(() => ModelArchive.Execute(Plan, log, secure, destination, true, Log, Cancellation.Token));
                if(result.ModelFolder!=null)Log(ModelSorting.ArchiveSummary(result)+"Directly relocated: "+result.MovedModelFiles+"\r\nSafe folder: "+result.ModelFolder);
                if(result.RecoveryPath!=null)Log("Protected files: "+result.ProtectedFiles+"; restored: "+result.RestoredFiles+"; package removals: "+result.RemovedPackages+"; Windows restart required: "+result.RebootRequired+"; Recovery: "+result.RecoveryPath);
                Log((Simulator == null ? "Removal" : "Simulation") + " finished: " + result.DeletedFiles + " files, " + result.DeletedFolders + " empty folders, " + result.DeletedRegistrations + " registration(s); " + result.Failures + " failure(s); cancelled=" + result.Cancelled + ". Audit: " + result.LogPath);
                if (Simulator != null) Log(Simulator.Storage.ReadText(log));ShowCleanupResult(result,null);
                offerRestart=continuation!=null&&!result.Cancelled&&(result.RebootRequired||result.RetryableFailures>0||DeferredCleanup.HasPending(Plan));
            }
            catch (Exception ex) { ShowCleanupResult(null,ex);Log("Cleanup stopped: " + ex.Message + ". Review the audit before retrying.");offerRestart=continuation!=null&&!(ex is OperationCanceledException)&&(DeferredCleanup.IsRetryable(ex)||DeferredCleanup.HasPending(Plan)); }
            if(offerRestart)await OfferRestart(continuation);
            }
            finally { EndWork(); }
        }
        private async Task SecurePresetsBeforeCleanup(CancellationToken token)
        {
            if (!PresetArchive.Relevant(Plan)) return;
            CleanupPlan plan = Plan;
            string alternative = null;
            try { plan.SavedPresets = await Task.Run(() => PresetArchive.Prepare(plan, plan.Scope.Desktop, token)); }
            catch (PresetDestinationException error)
            {
                token.ThrowIfCancellationRequested();
                alternative = Dialogs.ChoosePresetFolder(this, Simulator != null, error.Message);
                if (String.IsNullOrWhiteSpace(alternative)) throw new IOException("No alternative folder was selected. Desktop backup failed: "+error.Message, error);
            }
            if (alternative != null) plan.SavedPresets = await Task.Run(() => PresetArchive.Prepare(plan, alternative, token));
            Log("Profile backup verified: "+plan.SavedPresets.Folder);
        }
        private async Task OfferRestart(DeferredJob job){
            try {
                if(!Dialogs.Confirm(this,(Simulator==null?"Restart Windows in 60 seconds and finish this approved cleanup automatically at your first sign-in?":"SIMULATE a restart and one-shot continuation in memory?")+"\r\n\r\nSave your work. Windows will be asked to close applications normally. Only this Windows account and the reviewed roots are authorized. Busy roots will be fully rescanned; all non-model content in those roots is removable. Models/backups are protected and the chosen-folder safeguard runs before cleanup. Changed/replaced reviewed files and changed packages are preserved.\r\n\r\nThe authorization expires in 7 days and runs once. No process is forcibly terminated by Slicer Cleaner. If files remain busy, create a fresh review. You can cancel this queued restart/continuation on the result screen.","Approve restart and automatic continuation"))return;
                IDeferredRuntime runtime=await Task.Run(()=>{DeferredCleanup.AddSavedCopies(job,Plan);return InjectedRestartRuntime??(Simulator!=null?(IDeferredRuntime)new MemoryDeferredRuntime():new WindowsDeferredRuntime());});
                PendingRuntime=runtime;PendingJob=job.Id;
                await Task.Run(()=>DeferredCleanup.Schedule(job,runtime,true,Cancellation.Token));
                Log(Simulator==null?"Restart requested for 60 seconds from now. Automatic continuation is scheduled at your first sign-in after restart. Job: "+job.Id:"MEMORY ONLY: restart request simulated. No real task, reboot or native cleanup was invoked. Job: "+job.Id);
            }catch(Exception ex){Log("Restart/continuation was not fully scheduled: "+ex.Message+". If a queue was saved, cancel it with Cancel queued restart / continuation or it may run after your next manual restart.");}
        }
        private void CancelQueuedRestart(){try{if(PendingRuntime==null||PendingJob==null)return;PendingRuntime.Cancel(PendingJob);Log("Queued restart and automatic continuation cancelled. Saved model copies and reports are retained.");PendingJob=null;PendingRuntime=null;}catch(Exception ex){Log("Cancellation failed: "+ex.Message);}RefreshActions();}
        private void Export()
        {
            if (Plan == null) return;
            try
            {
                if (Simulator != null) { string path = VirtualStorage.Boundary + @"\Reports\plan-" + Guid.NewGuid().ToString("N") + ".csv"; Simulator.Storage.EnsureDirectory(Path.GetDirectoryName(path)); Reports.Export(Plan, path); Log("VIRTUAL CSV (memory only):\r\n" + Simulator.Storage.ReadText(path)); Tabs.SelectedIndex = ActivityPage; }
                else using (SaveFileDialog dialog = new SaveFileDialog { Filter = "CSV report|*.csv", FileName = "SlicerCleaner-" + Plan.Product.Id + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".csv", OverwritePrompt = true }) { if (dialog.ShowDialog(this) == DialogResult.OK) { Reports.Export(Plan, dialog.FileName); Log("Plan exported: " + dialog.FileName); } }
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Export blocked"); }
        }
        private void AddPortable()
        {
            Product product = Selected == null ? (Products.SelectedItems.Count == 1 ? (Product)Products.SelectedItems[0].Tag : null) : Selected.Product;
            if (product == null || !product.CanClean) return;
            if (Simulator != null) { MessageBox.Show(this, "The simulator accepts no real folders. Reset virtual samples to continue.", "Memory only"); return; }
            using (FolderBrowserDialog dialog = new FolderBrowserDialog { Description = "Choose a dedicated " + product.Name + " application or data folder. No cleanup starts here.", ShowNewFolderButton = false })
                if (dialog.ShowDialog(this) == DialogResult.OK) try { if (Inventory == null) { MessageBox.Show(this, "Run Find slicers first."); return; } Discovery.AddPortable(Inventory, product, dialog.SelectedPath, new WindowsExecutionScope(product)); InvalidatePlan(); PopulateInventory(); Tabs.SelectedIndex = 0; } catch (Exception ex) { MessageBox.Show(this, ex.Message, "Portable folder blocked"); }
        }
        private void AddConfirmedData()
        {
            if (Simulator != null || Inventory == null) return;
            Product p = Selected == null ? (Products.SelectedItems.Count == 1 ? (Product)Products.SelectedItems[0].Tag : null) : Selected.Product;
            if (p == null || !p.CanClean) return;
            using (FolderBrowserDialog dialog = new FolderBrowserDialog { Description = "Choose the dedicated " + p.Name + " data/cache/temp folder identified in its own settings or documentation.", ShowNewFolderButton = false })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (MessageBox.Show(this, "Confirm you have verified this folder belongs exclusively to " + p.Name + ":\r\n\r\n" + dialog.SelectedPath + "\r\n\r\nUse the slicer's Configuration Folder command or vendor documentation to establish ownership. Do not select a vendor/general parent. Known model/project filename extensions are retained. All other content in this approved folder, including opaque databases and embedded projects, is removable. This adds a review entry only.", "Confirm dedicated residue ownership", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                try { Discovery.AddConfirmedData(Inventory, p, dialog.SelectedPath, new WindowsExecutionScope(p), true); InvalidatePlan(); PopulateInventory(); Tabs.SelectedIndex = 0; }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "Residue folder blocked"); }
            }
        }
        private void OpenSettings() { if (Simulator != null) return; try { RuntimeIsolation.RequireProductionAccess(); Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true }); } catch (Exception ex) { Log(ex.Message); } }
        private static string Bytes(long value) { return value >= 1048576 ? (value / 1048576.0).ToString("N1") + " MB" : value >= 1024 ? (value / 1024.0).ToString("N1") + " KB" : value + " B"; }
    }
}
