using System;
using System.Drawing;
using System.Windows.Forms;
namespace SlicerCleaner
{
    public sealed partial class MainForm
    {
        private Panel Chrome;
        private Icon OwnedWindowIcon;
        private bool WindowDragging;
        private Point WindowDragOffset;
        private void BuildWindow(Control content){
            using(System.IO.Stream stream=typeof(MainForm).Assembly.GetManifestResourceStream("SlicerCleaner.AppIcon.ico")){
                if(stream==null)throw new InvalidOperationException("The application icon is missing.");
                using(Icon embedded=new Icon(stream))OwnedWindowIcon=(Icon)embedded.Clone();Icon=OwnedWindowIcon;
            }
            Disposed+=delegate{if(OwnedWindowIcon!=null){OwnedWindowIcon.Dispose();OwnedWindowIcon=null;}};
            FormBorderStyle=FormBorderStyle.None;
            MaximizedBounds=Screen.FromControl(this).WorkingArea;
            TableLayoutPanel window=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(1),Margin=new Padding(0)};
            window.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            window.RowStyles.Add(new RowStyle(SizeType.Absolute,43));window.RowStyles.Add(new RowStyle(SizeType.Percent,100));window.RowStyles.Add(new RowStyle(SizeType.Absolute,4));
            Chrome=new Panel{Dock=DockStyle.Fill,Margin=new Padding(0),Padding=new Padding(18,0,4,0)};
            Label title=new Label{Text="SLICER CLEANER"+(Simulator!=null?"  /  SIMULATOR":""),Font=UiFont(8.5f,FontStyle.Bold),Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Tag="muted"};
            FlowLayoutPanel buttons=new FlowLayoutPanel{Dock=DockStyle.Right,Width=132,WrapContents=false,Padding=new Padding(0,3,0,0),Margin=new Padding(0)};
            Button minimize=WindowButton("−","Minimize",delegate{WindowState=FormWindowState.Minimized;}),maximize=WindowButton("□","Maximize or restore",delegate{ToggleMaximize();}),close=WindowButton("×","Close",delegate{Close();});
            buttons.Controls.AddRange(new Control[]{minimize,maximize,close});Chrome.Controls.Add(title);Chrome.Controls.Add(buttons);
            foreach(Control drag in new Control[]{Chrome,title}){
                drag.MouseDown+=delegate(object sender,MouseEventArgs e){if(e.Button!=MouseButtons.Left||WindowState==FormWindowState.Maximized)return;WindowDragging=true;WindowDragOffset=new Point(MousePosition.X-Left,MousePosition.Y-Top);((Control)sender).Capture=true;};
                drag.MouseMove+=delegate{if(WindowDragging)Location=new Point(MousePosition.X-WindowDragOffset.X,MousePosition.Y-WindowDragOffset.Y);};
                drag.MouseUp+=delegate(object sender,MouseEventArgs e){WindowDragging=false;((Control)sender).Capture=false;};
                drag.MouseCaptureChanged+=delegate(object sender,EventArgs e){if(!((Control)sender).Capture)WindowDragging=false;};
                drag.DoubleClick+=delegate{ToggleMaximize();};
            }
            window.Controls.Add(Chrome,0,0);window.Controls.Add(content,0,1);window.Controls.Add(Progress,0,2);Controls.Add(window);
        }
        private Button WindowButton(string text,string description,EventHandler action){Button b=new WindowGlyphButton{Text=text,Size=new Size(44,36),Margin=new Padding(0),Font=UiFont(15),AccessibleName=description,TabStop=false};b.Click+=action;return b;}
        private void ToggleMaximize(){WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;}
        protected override void WndProc(ref Message m){
            const int hitTest=0x84;
            if(m.Msg==hitTest&&FormBorderStyle==FormBorderStyle.None&&WindowState==FormWindowState.Normal){
                long packed=m.LParam.ToInt64();Point p=PointToClient(new Point((short)(packed&65535),(short)((packed>>16)&65535)));
                bool left=p.X<7,right=p.X>=ClientSize.Width-7,top=p.Y<7,bottom=p.Y>=ClientSize.Height-7;
                int edge=top?(left?13:right?14:12):bottom?(left?16:right?17:15):left?10:right?11:0;
                if(edge!=0){m.Result=(IntPtr)edge;return;}
            }
            base.WndProc(ref m);
        }
    }
    internal sealed class WindowGlyphButton:Button,IThemed
    {
        private ThemePalette Theme=new ThemePalette(190);private bool Hover,Pressed;
        internal WindowGlyphButton(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);Cursor=Cursors.Hand;}
        public void ApplyTheme(ThemePalette theme){Theme=theme;BackColor=theme.Page;Invalidate();}
        protected override void OnMouseEnter(EventArgs e){Hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){Hover=false;Pressed=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left)Pressed=true;Invalidate();base.OnMouseDown(e);}
        protected override void OnMouseUp(MouseEventArgs e){Pressed=false;Invalidate();base.OnMouseUp(e);}
        protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)Pressed=false;Invalidate();base.OnMouseCaptureChanged(e);}
        protected override void OnPaintBackground(PaintEventArgs e){UiPaint.Background(e,ClientRectangle,BackColor);}
        protected override void OnPaint(PaintEventArgs e){
            UiPaint.Background(e,ClientRectangle,BackColor);e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;bool close=Text=="×";Color ink=Theme.Text;
            if(Hover||Pressed){Color accent=close?Theme.Danger:Theme.Accent;RectangleF area=new RectangleF(2.5f,2.5f,Width-5,Height-5);Color fill=Theme.HighContrast?SystemColors.Highlight:ThemePalette.Mix(accent,Theme.Surface,Pressed?.24:.14);UiPaint.Fill(e.Graphics,area,5,fill);UiPaint.Stroke(e.Graphics,area,5,Theme.HighContrast?SystemColors.Highlight:ThemePalette.Mix(accent,Theme.Surface,.45));ink=Theme.HighContrast?SystemColors.HighlightText:close?Theme.Danger:Theme.Text;}
            float unit=DeviceDpi/96f,cx=Width/2f,cy=Height/2f,half=4.5f*unit;
            using(Pen pen=new Pen(ink,Math.Max(1,unit))){if(close){e.Graphics.DrawLine(pen,cx-half,cy-half,cx+half,cy+half);e.Graphics.DrawLine(pen,cx-half,cy+half,cx+half,cy-half);}else if(Text=="−")e.Graphics.DrawLine(pen,cx-half,cy,cx+half,cy);else{
                    Form owner=FindForm();if(owner!=null&&owner.WindowState==FormWindowState.Maximized){e.Graphics.DrawRectangle(pen,cx-half+2*unit,cy-half,half*2,half*2);using(Brush b=new SolidBrush(Hover||Pressed?(Theme.HighContrast?SystemColors.Highlight:ThemePalette.Mix(Theme.Accent,Theme.Surface,Pressed?.24:.14)):BackColor))e.Graphics.FillRectangle(b,cx-half,cy-half+2*unit,half*2,half*2);e.Graphics.DrawRectangle(pen,cx-half,cy-half+2*unit,half*2,half*2);}else e.Graphics.DrawRectangle(pen,cx-half,cy-half,half*2,half*2);
                }}
        }
    }
}
