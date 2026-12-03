using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
namespace SlicerCleaner
{
    internal sealed class ThemePalette
    {
        public readonly int Hue;
        public readonly Color Accent,AccentSoft,Page,Surface,Text,Muted,Border,Sidebar,SidebarEnd;
        public readonly Color Danger=Color.FromArgb(174,42,61),Success=Color.FromArgb(24,111,81),Warning=Color.FromArgb(132,84,13);
        public readonly bool HighContrast;
        public ThemePalette(int hue,bool highContrast=false){
            Hue=((hue%360)+360)%360;HighContrast=highContrast;
            Color accent=Hsl(Hue,.74,.38);double light=.38;
            while(Contrast(accent,Color.White)<4.6&&light>.10){light-=.005;accent=Hsl(Hue,.74,light);}
            Accent=highContrast?SystemColors.Highlight:accent;AccentSoft=highContrast?SystemColors.Highlight:Mix(accent,Color.White,.09);
            Page=highContrast?SystemColors.Control:Mix(accent,Color.FromArgb(225,225,225),.13);
            Surface=highContrast?SystemColors.Window:Color.White;Text=highContrast?SystemColors.WindowText:Color.FromArgb(30,46,64);
            Muted=highContrast?SystemColors.WindowText:Color.FromArgb(68,81,96);Border=highContrast?SystemColors.WindowText:Mix(accent,Color.FromArgb(155,155,155),.18);
            Sidebar=highContrast?SystemColors.Control:Hsl(Hue,.28,.105);SidebarEnd=highContrast?SystemColors.Control:Hsl(Hue,.32,.16);
        }
        internal static Color Mix(Color a,Color b,double amount){return Color.FromArgb((int)Math.Round(a.R*amount+b.R*(1-amount)),(int)Math.Round(a.G*amount+b.G*(1-amount)),(int)Math.Round(a.B*amount+b.B*(1-amount)));}
        internal static Color Hsl(double h,double s,double l){
            h=((h%360)+360)%360;double c=(1-Math.Abs(2*l-1))*s,x=c*(1-Math.Abs((h/60)%2-1)),m=l-c/2,r=0,g=0,b=0;
            if(h<60){r=c;g=x;}else if(h<120){r=x;g=c;}else if(h<180){g=c;b=x;}else if(h<240){g=x;b=c;}else if(h<300){r=x;b=c;}else{r=c;b=x;}
            return Color.FromArgb((int)Math.Round((r+m)*255),(int)Math.Round((g+m)*255),(int)Math.Round((b+m)*255));
        }
        private static double Linear(byte value){double c=value/255.0;return c<=.04045?c/12.92:Math.Pow((c+.055)/1.055,2.4);}
        internal static double Luminance(Color color){return .2126*Linear(color.R)+.7152*Linear(color.G)+.0722*Linear(color.B);}
        internal static double Contrast(Color a,Color b){double x=Luminance(a),y=Luminance(b);return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);}
    }
    internal interface IThemed {void ApplyTheme(ThemePalette theme);}
    internal static class UiPaint
    {
        internal static int Dpi(Control control,int value){return (int)Math.Round(value*control.DeviceDpi/96.0);}

        internal static void Text(Graphics g,string text,Font font,Rectangle bounds,Color color,TextFormatFlags flags){
            if(bounds.Width<=0||bounds.Height<=0||String.IsNullOrEmpty(text))return;
            GraphicsState state=g.Save();try{g.SetClip(bounds,CombineMode.Intersect);g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                using(StringFormat format=new StringFormat())using(Brush brush=new SolidBrush(color)){
                    format.Alignment=(flags&TextFormatFlags.HorizontalCenter)!=0?StringAlignment.Center:(flags&TextFormatFlags.Right)!=0?StringAlignment.Far:StringAlignment.Near;
                    format.LineAlignment=(flags&TextFormatFlags.VerticalCenter)!=0?StringAlignment.Center:(flags&TextFormatFlags.Bottom)!=0?StringAlignment.Far:StringAlignment.Near;
                    if((flags&TextFormatFlags.SingleLine)!=0)format.FormatFlags|=StringFormatFlags.NoWrap;
                    format.Trimming=(flags&TextFormatFlags.EndEllipsis)!=0?StringTrimming.EllipsisCharacter:StringTrimming.None;
                    format.HotkeyPrefix=System.Drawing.Text.HotkeyPrefix.None;g.DrawString(text,font,brush,bounds,format);
                }
            }finally{g.Restore(state);}
        }
        internal static void Background(PaintEventArgs e,Rectangle bounds,Color color){using(Brush b=new SolidBrush(color))e.Graphics.FillRectangle(b,bounds);}
        internal static GraphicsPath Rounded(RectangleF bounds,float radius){
            GraphicsPath p=new GraphicsPath();float d=Math.Max(1,Math.Min(radius*2,Math.Min(bounds.Width,bounds.Height)));
            p.AddArc(bounds.X,bounds.Y,d,d,180,90);p.AddArc(bounds.Right-d,bounds.Y,d,d,270,90);p.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90);p.AddArc(bounds.X,bounds.Bottom-d,d,d,90,90);p.CloseFigure();return p;
        }
        internal static void Fill(Graphics g,RectangleF bounds,float radius,Color color){using(GraphicsPath p=Rounded(bounds,radius))using(Brush b=new SolidBrush(color))g.FillPath(b,p);}
        internal static void Stroke(Graphics g,RectangleF bounds,float radius,Color color){using(GraphicsPath p=Rounded(bounds,radius))using(Pen pen=new Pen(color))g.DrawPath(pen,p);}
        internal static void Stack(Graphics g,Rectangle rect,Color accent){
            float x=rect.X+rect.Width/2f,y=rect.Y+rect.Height*.22f,w=rect.Width*.42f,h=rect.Height*.19f;
            for(int i=2;i>=0;i--){float shift=i*rect.Height*.18f;PointF[] pts={new PointF(x,y+shift),new PointF(x+w,y+h+shift),new PointF(x,y+2*h+shift),new PointF(x-w,y+h+shift)};
                using(Brush b=new SolidBrush(i==0?accent:ThemePalette.Mix(accent,Color.FromArgb(17,30,43),i==1?.60:.30)))g.FillPolygon(b,pts);
                using(Pen pen=new Pen(Color.FromArgb(i==0?210:95,Color.White),1.1f))g.DrawPolygon(pen,pts);
            }
        }
    }
    internal sealed class SurfaceCard:Panel,IThemed
    {
        private ThemePalette Theme=new ThemePalette(190);public bool Tinted;
        public SurfaceCard(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);BackColor=Color.White;Padding=new Padding(12);Margin=new Padding(0);}
        protected override void OnPaintBackground(PaintEventArgs e){UiPaint.Background(e,ClientRectangle,Theme.Page);}
        public void ApplyTheme(ThemePalette theme){Theme=theme;BackColor=Tinted?ThemePalette.Mix(theme.Accent,theme.Surface,.035):theme.Surface;Invalidate();}
        protected override void OnPaint(PaintEventArgs e){e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;UiPaint.Fill(e.Graphics,new RectangleF(.5f,.5f,Width-1,Height-1),13,BackColor);UiPaint.Stroke(e.Graphics,new RectangleF(.5f,.5f,Width-1,Height-1),13,Theme.Border);base.OnPaint(e);}
    }
    internal sealed class SidebarPanel:Panel,IThemed
    {
        private ThemePalette Theme=new ThemePalette(190);
        public SidebarPanel(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
        public void ApplyTheme(ThemePalette theme){Theme=theme;BackColor=theme.Sidebar;Invalidate();}
        protected override void OnPaintBackground(PaintEventArgs e){using(Brush b=new LinearGradientBrush(ClientRectangle,Theme.Sidebar,Theme.SidebarEnd,110))e.Graphics.FillRectangle(b,ClientRectangle);}
    }
    internal sealed class BrandMark:Control,IThemed
    {
        private ThemePalette Theme=new ThemePalette(190);
        public BrandMark(){SetStyle(ControlStyles.SupportsTransparentBackColor|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);BackColor=Color.Transparent;AccessibleName="Slicer Cleaner";}
        public void ApplyTheme(ThemePalette theme){Theme=theme;Invalidate();}
        private Rectangle Box(int x,int y,int width,int height){return new Rectangle(UiPaint.Dpi(this,x),UiPaint.Dpi(this,y),UiPaint.Dpi(this,width),UiPaint.Dpi(this,height));}
        protected override void OnPaint(PaintEventArgs e){e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;UiPaint.Stack(e.Graphics,Box(0,2,54,55),Theme.Accent);using(Font title=new Font(Font.FontFamily,16,FontStyle.Bold))using(Font subtitle=new Font(Font.FontFamily,8.5f)){Color text=Theme.HighContrast?SystemColors.ControlText:Color.White;UiPaint.Text(e.Graphics,"Slicer",title,Box(64,5,145,26),text,TextFormatFlags.NoPrefix|TextFormatFlags.Left);UiPaint.Text(e.Graphics,"Cleaner",title,Box(64,29,145,27),text,TextFormatFlags.NoPrefix|TextFormatFlags.Left);UiPaint.Text(e.Graphics,"SPACE FOR A FRESH START",subtitle,Box(7,75,205,20),Theme.HighContrast?text:Color.FromArgb(173,195,210),TextFormatFlags.NoPrefix|TextFormatFlags.Left);}}
    }
    internal enum ButtonRole {Secondary,Primary,Danger}
    internal sealed class SurfaceButton:Button,IThemed
    {
        private ThemePalette Theme=new ThemePalette(190);private bool Hover,Pressed;internal ButtonRole Role;
        public SurfaceButton(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;AutoSize=true;MinimumSize=new Size(0,40);Padding=new Padding(14,6,14,6);Margin=new Padding(0,0,9,0);SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);Cursor=Cursors.Hand;}
        protected override void OnPaintBackground(PaintEventArgs e){UiPaint.Background(e,ClientRectangle,BackColor);}
        public void ApplyTheme(ThemePalette theme){Theme=theme;Invalidate();}
        public override Size GetPreferredSize(Size proposedSize){Size text=TextRenderer.MeasureText(Text,Font);return new Size(text.Width+UiPaint.Dpi(this,30),UiPaint.Dpi(this,40));}
        protected override void OnMouseEnter(EventArgs e){Hover=true;Invalidate();base.OnMouseEnter(e);}protected override void OnMouseLeave(EventArgs e){Hover=false;Pressed=false;Invalidate();base.OnMouseLeave(e);}protected override void OnMouseDown(MouseEventArgs e){Pressed=true;Invalidate();base.OnMouseDown(e);}protected override void OnMouseUp(MouseEventArgs e){Pressed=false;Invalidate();base.OnMouseUp(e);}protected override void OnEnabledChanged(EventArgs e){Invalidate();base.OnEnabledChanged(e);}
        protected override void OnPaint(PaintEventArgs e){
            UiPaint.Background(e,ClientRectangle,BackColor);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;Color fill=Role==ButtonRole.Primary?Theme.Accent:Role==ButtonRole.Danger?Theme.Danger:Theme.Surface;
            Color text=Role==ButtonRole.Secondary?Theme.Text:Color.White;
            if(!Enabled){fill=Theme.HighContrast?SystemColors.Control:Color.FromArgb(232,237,242);text=Theme.HighContrast?SystemColors.GrayText:Color.FromArgb(121,133,147);}else if(Pressed)fill=ThemePalette.Mix(Color.Black,fill,.13);else if(Hover)fill=Role==ButtonRole.Secondary?Theme.AccentSoft:ThemePalette.Mix(Color.White,fill,.08);
            if(Theme.HighContrast&&Enabled){fill=Role==ButtonRole.Secondary?SystemColors.Window:SystemColors.Highlight;text=Role==ButtonRole.Secondary?SystemColors.WindowText:SystemColors.HighlightText;}
            UiPaint.Fill(e.Graphics,new RectangleF(.5f,.5f,Width-1,Height-1),9,fill);if(Role==ButtonRole.Secondary||!Enabled)UiPaint.Stroke(e.Graphics,new RectangleF(.5f,.5f,Width-1,Height-1),9,Theme.Border);
            UiPaint.Text(e.Graphics,Text,Font,Rectangle.Inflate(ClientRectangle,-10,-3),text,TextFormatFlags.NoPrefix|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(ClientRectangle,-5,-5),text,fill);
        }
    }
    internal sealed class CenteredButtonRow:Panel
    {
        private bool Arranging;
        internal CenteredButtonRow(){Margin=new Padding(0);SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
        protected override void OnLayout(LayoutEventArgs e){
            base.OnLayout(e);if(Arranging||Controls.Count==0)return;Arranging=true;
            try{int gap=UiPaint.Dpi(this,8),width=gap*(Controls.Count-1);foreach(Control child in Controls)width+=child.GetPreferredSize(Size.Empty).Width;
                Rectangle area=DisplayRectangle;int x=area.Left+(area.Width-width)/2;
                foreach(Control child in Controls){Size size=child.GetPreferredSize(Size.Empty);child.Dock=DockStyle.None;child.Anchor=AnchorStyles.Top|AnchorStyles.Left;child.Margin=new Padding(0);child.SetBounds(x,area.Top+(area.Height-size.Height)/2,size.Width,size.Height);x+=size.Width+gap;}
            }finally{Arranging=false;}
        }
    }
    internal sealed class NavigationButton:Button,IThemed
    {
        private ThemePalette Theme=new ThemePalette(190);internal bool Active;internal string Caption,Number;private bool Hover;
        public NavigationButton(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;Height=62;Dock=DockStyle.Top;Margin=new Padding(0,0,0,8);Cursor=Cursors.Hand;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
        protected override void OnPaintBackground(PaintEventArgs e){UiPaint.Background(e,ClientRectangle,BackColor);}
        public void ApplyTheme(ThemePalette theme){Theme=theme;BackColor=theme.Sidebar;Invalidate();}
        protected override void OnMouseEnter(EventArgs e){Hover=true;Invalidate();base.OnMouseEnter(e);}protected override void OnMouseLeave(EventArgs e){Hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaint(PaintEventArgs e){
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;UiPaint.Background(e,ClientRectangle,BackColor);Color fill=Active?Theme.Accent:Hover?ThemePalette.Mix(Color.White,Theme.Sidebar,.07):Theme.Sidebar;
            if(Theme.HighContrast)fill=Active?SystemColors.Highlight:SystemColors.Control;
            UiPaint.Fill(e.Graphics,new RectangleF(.5f,.5f,Width-1,Height-1),10,fill);
            Color text=Theme.HighContrast?(Active?SystemColors.HighlightText:SystemColors.ControlText):Active?Color.White:Color.FromArgb(215,226,235);if(!Enabled&&!Theme.HighContrast)text=Color.FromArgb(139,159,174);
            using(Font n=new Font(Font.FontFamily,9,FontStyle.Bold))using(Font title=new Font(Font.FontFamily,9.7f,FontStyle.Bold))using(Font sub=new Font(Font.FontFamily,8.1f)){
                Rectangle badge=new Rectangle(UiPaint.Dpi(this,10),UiPaint.Dpi(this,15),UiPaint.Dpi(this,30),UiPaint.Dpi(this,30));UiPaint.Fill(e.Graphics,badge,8,Theme.HighContrast?SystemColors.ControlDark:ThemePalette.Mix(Color.White,fill,.12));UiPaint.Text(e.Graphics,Number,n,badge,text,TextFormatFlags.NoPrefix|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                UiPaint.Text(e.Graphics,Text,title,new Rectangle(UiPaint.Dpi(this,49),UiPaint.Dpi(this,9),Width-UiPaint.Dpi(this,53),UiPaint.Dpi(this,24)),text,TextFormatFlags.NoPrefix|TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);UiPaint.Text(e.Graphics,Caption??"",sub,new Rectangle(UiPaint.Dpi(this,49),UiPaint.Dpi(this,32),Width-UiPaint.Dpi(this,53),UiPaint.Dpi(this,22)),text,TextFormatFlags.NoPrefix|TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            }
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(ClientRectangle,-5,-5),text,fill);
        }
    }
    internal sealed class ChoiceToggle:CheckBox,IThemed
    {
        private ThemePalette Theme=new ThemePalette(190);
        public ChoiceToggle(){AutoSize=true;MinimumSize=new Size(0,29);UseVisualStyleBackColor=false;Margin=new Padding(0,0,18,0);SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
        protected override void OnPaintBackground(PaintEventArgs e){UiPaint.Background(e,ClientRectangle,BackColor);}
        public void ApplyTheme(ThemePalette theme){Theme=theme;Invalidate();}
        public override Size GetPreferredSize(Size proposedSize){Size text=TextRenderer.MeasureText(Text,Font);return new Size(text.Width+UiPaint.Dpi(this,31),Math.Max(UiPaint.Dpi(this,29),text.Height+UiPaint.Dpi(this,8)));}
        protected override void OnPaint(PaintEventArgs e){
            UiPaint.Background(e,ClientRectangle,BackColor);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;int y=(Height-18)/2;Color fill=Checked?Theme.Accent:Theme.Surface;
            if(!Enabled)fill=Theme.HighContrast?SystemColors.Control:Color.FromArgb(231,236,241);UiPaint.Fill(e.Graphics,new RectangleF(1,y,18,18),5,fill);UiPaint.Stroke(e.Graphics,new RectangleF(1,y,18,18),5,Checked?Theme.Accent:Theme.Muted);
            if(Checked)using(Pen pen=new Pen(!Enabled?Theme.Muted:Theme.HighContrast?SystemColors.HighlightText:Color.White,2)){pen.StartCap=LineCap.Round;pen.EndCap=LineCap.Round;e.Graphics.DrawLines(pen,new[]{new Point(5,y+9),new Point(8,y+12),new Point(15,y+5)});}
            UiPaint.Text(e.Graphics,Text,Font,new Rectangle(27,0,Math.Max(1,Width-29),Height),Enabled?Theme.Text:Theme.Muted,TextFormatFlags.NoPrefix|TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,new Rectangle(25,2,Math.Max(1,Width-28),Height-4),Theme.Text,BackColor);
        }
    }
    internal sealed class HueSlider:Control,IThemed
    {
        private int HueValue=190;private bool Dragging;private ThemePalette Theme=new ThemePalette(190);internal event EventHandler ValueChanged;
        internal int Value{get{return HueValue;}set{int next=Math.Max(0,Math.Min(359,value));if(next==HueValue)return;HueValue=next;Invalidate();AccessibilityNotifyClients(AccessibleEvents.ValueChange,-1);if(ValueChanged!=null)ValueChanged(this,EventArgs.Empty);}}
        public HueSlider(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable|ControlStyles.SupportsTransparentBackColor,true);BackColor=Color.Transparent;TabStop=true;Height=38;Cursor=Cursors.Hand;AccessibleName="Interface hue";AccessibleDescription="Use arrow keys to change hue. Home resets to red; End selects 359 degrees.";AccessibleRole=AccessibleRole.Slider;}
        public void ApplyTheme(ThemePalette theme){Theme=theme;Invalidate();}
        protected override AccessibleObject CreateAccessibilityInstance(){return new HueAccessibility(this);}
        private sealed class HueAccessibility:ControlAccessibleObject{private readonly HueSlider Slider;internal HueAccessibility(HueSlider owner):base(owner){Slider=owner;}public override string Value{get{return Slider.Value.ToString(CultureInfo.InvariantCulture);}set{int hue;if(Int32.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out hue))Slider.Value=hue;}}}
        protected override bool IsInputKey(Keys keyData){Keys k=keyData&Keys.KeyCode;return k==Keys.Left||k==Keys.Right||k==Keys.Up||k==Keys.Down||k==Keys.Home||k==Keys.End||base.IsInputKey(keyData);}
        protected override void OnKeyDown(KeyEventArgs e){int step=e.Shift?10:1;switch(e.KeyCode){case Keys.Left:case Keys.Down:Value-=step;e.Handled=true;break;case Keys.Right:case Keys.Up:Value+=step;e.Handled=true;break;case Keys.Home:Value=0;e.Handled=true;break;case Keys.End:Value=359;e.Handled=true;break;}base.OnKeyDown(e);}
        private void Pick(int x){Value=(int)Math.Round(Math.Max(0,Math.Min(1,(x-12.0)/Math.Max(1,Width-24)))*359);}
        protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left){Focus();Dragging=true;Capture=true;Pick(e.X);}base.OnMouseDown(e);}
        protected override void OnMouseMove(MouseEventArgs e){if(Dragging)Pick(e.X);base.OnMouseMove(e);}
        protected override void OnMouseUp(MouseEventArgs e){if(e.Button==MouseButtons.Left){Dragging=false;Capture=false;}base.OnMouseUp(e);}
        protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)Dragging=false;base.OnMouseCaptureChanged(e);}
        protected override void OnGotFocus(EventArgs e){Invalidate();base.OnGotFocus(e);}protected override void OnLostFocus(EventArgs e){Invalidate();base.OnLostFocus(e);}
        protected override void OnPaint(PaintEventArgs e){
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;RectangleF track=new RectangleF(12,(Height-8)/2f,Math.Max(1,Width-24),8);
            using(GraphicsPath p=UiPaint.Rounded(track,4))using(LinearGradientBrush gradient=new LinearGradientBrush(track,Color.Red,Color.Red,0f)){
                gradient.InterpolationColors=new ColorBlend{Positions=new[]{0f,1/6f,2/6f,3/6f,4/6f,5/6f,1f},Colors=new[]{Color.Red,Color.Yellow,Color.Lime,Color.Cyan,Color.Blue,Color.Magenta,Color.Red}};if(Theme.HighContrast)using(Brush b=new SolidBrush(SystemColors.WindowText))e.Graphics.FillPath(b,p);else e.Graphics.FillPath(gradient,p);
            }
            float x=12+(Width-24)*Value/359f;using(Brush outer=new SolidBrush(Theme.HighContrast?SystemColors.Highlight:Color.White))using(Pen edge=new Pen(Theme.Sidebar,2)){e.Graphics.FillEllipse(outer,x-8,Height/2f-8,16,16);e.Graphics.DrawEllipse(edge,x-8,Height/2f-8,16,16);}if(Focused&&ShowFocusCues)using(Pen focus=new Pen(Theme.HighContrast?SystemColors.WindowText:Color.White,1)){e.Graphics.DrawEllipse(focus,x-11,Height/2f-11,22,22);}
        }
    }
    internal sealed class ReviewList:ListView,IThemed
    {
        private ThemePalette Theme=new ThemePalette(190);private readonly ImageList RowSpacing;
        public ReviewList(){View=View.Details;FullRowSelect=true;HideSelection=false;BorderStyle=BorderStyle.None;OwnerDraw=true;GridLines=false;DoubleBuffered=true;ShowItemToolTips=true;RowSpacing=new ImageList{ImageSize=new Size(1,31)};SmallImageList=RowSpacing;}
        public void ApplyTheme(ThemePalette theme){Theme=theme;BackColor=theme.Surface;ForeColor=theme.Text;Invalidate();}
        protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);FitColumns();}
        protected override void OnLayout(LayoutEventArgs e){base.OnLayout(e);FitColumns();}
        private void FitColumns(){if(Columns.Count<3||ClientSize.Width<350)return;int width=ClientSize.Width-SystemInformation.VerticalScrollBarWidth-(CheckBoxes?26:6);bool files=Columns[0].Text=="Action",inventory=Columns[1].Text=="Location";bool categorized=files&&Columns.Count==4;double[] weights=categorized?new[]{.09,.18,.62,.11}:Columns.Count==4?new[]{.09,.34,.11,.46}:files?new[]{.13,.74,.13}:inventory?new[]{.32,.49,.19}:Columns[0].Text=="Product"?new[]{.42,.20,.38}:Columns[0].Text=="Location to clean"?new[]{.66,.20,.14}:new[]{.42,.20,.38};int[] minimum=categorized?new[]{78,150,170,68}:Columns.Count==4?new[]{77,180,68,200}:files?new[]{78,170,68}:new[]{150,80,84};int remaining=width;for(int i=0;i<Columns.Count;i++){int next=i==Columns.Count-1?remaining:Math.Max(minimum[i],(int)(width*weights[i]));int desired=Math.Max(minimum[i],next);if(Columns[i].Width!=desired)Columns[i].Width=desired;remaining-=desired;}}
        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e){using(Brush b=new SolidBrush(Theme.HighContrast?SystemColors.Control:Color.FromArgb(245,248,251)))e.Graphics.FillRectangle(b,e.Bounds);using(Font bold=new Font(Font,FontStyle.Bold))UiPaint.Text(e.Graphics,e.Header.Text,bold,Rectangle.Inflate(e.Bounds,-10,0),Theme.Muted,TextFormatFlags.NoPrefix|TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);using(Pen pen=new Pen(Theme.Border))e.Graphics.DrawLine(pen,e.Bounds.Left,e.Bounds.Bottom-1,e.Bounds.Right,e.Bounds.Bottom-1);}
        protected override void OnDrawItem(DrawListViewItemEventArgs e){if(View!=View.Details)e.DrawDefault=true;}
        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e){
            bool selected=e.Item.Selected;Color bg=selected?Theme.AccentSoft:Theme.Surface,fg=selected&&Theme.HighContrast?SystemColors.HighlightText:Theme.Text;
            using(Brush b=new SolidBrush(bg))e.Graphics.FillRectangle(b,e.Bounds);Rectangle text=new Rectangle(e.Bounds.Left+10,e.Bounds.Top,e.Bounds.Width-18,e.Bounds.Height);
            if(CheckBoxes&&e.ColumnIndex==0){Rectangle box=new Rectangle(e.Bounds.Left+8,e.Bounds.Top+(e.Bounds.Height-16)/2,16,16);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;UiPaint.Fill(e.Graphics,box,4,e.Item.Checked?Theme.Accent:Theme.Surface);UiPaint.Stroke(e.Graphics,box,4,e.Item.Checked?Theme.Accent:Theme.Muted);if(e.Item.Checked)using(Pen pen=new Pen(Color.White,1.8f))e.Graphics.DrawLines(pen,new[]{new Point(box.Left+3,box.Top+8),new Point(box.Left+6,box.Top+11),new Point(box.Left+13,box.Top+4)});text.X+=24;text.Width-=24;}
            string value=e.SubItem.Text;bool status=e.ColumnIndex==0&&(value=="REMOVE"||value=="SECURE"||value=="KEEP");
            if(status){Color semantic=value=="REMOVE"?Theme.Danger:value=="SECURE"?Theme.Success:Theme.Muted;UiPaint.Fill(e.Graphics,new RectangleF(text.Left-3,text.Top+6,Math.Min(63,text.Width),text.Height-12),5,Theme.HighContrast?bg:ThemePalette.Mix(semantic,Theme.Surface,.08));using(Font bold=new Font(Font.FontFamily,8,FontStyle.Bold))UiPaint.Text(e.Graphics,value,bold,text,Theme.HighContrast?fg:semantic,TextFormatFlags.NoPrefix|TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);}
            else UiPaint.Text(e.Graphics,value,Font,text,fg,TextFormatFlags.NoPrefix|TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
            using(Pen pen=new Pen(Theme.HighContrast?Theme.Border:Color.FromArgb(237,241,246)))e.Graphics.DrawLine(pen,e.Bounds.Left,e.Bounds.Bottom-1,e.Bounds.Right,e.Bounds.Bottom-1);
            if(e.ColumnIndex==0&&e.Item.Focused&&Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(e.Bounds,-2,-2),fg,bg);
        }
        protected override void Dispose(bool disposing){if(disposing){SmallImageList=null;RowSpacing.Dispose();}base.Dispose(disposing);}
    }
    internal sealed class FilterChoice:Button,IThemed {
        private ThemePalette Theme=new ThemePalette(190);private int Selected=-1;
        internal readonly System.Collections.Generic.List<string> Items=new System.Collections.Generic.List<string>();
        internal event EventHandler SelectedIndexChanged;
        internal int SelectedIndex{get{return Selected;}set{if(value< -1||value>=Items.Count)throw new ArgumentOutOfRangeException("value");if(value==Selected)return;Selected=value;Text=value<0?"View":Items[value];Invalidate();if(SelectedIndexChanged!=null)SelectedIndexChanged(this,EventArgs.Empty);}}
        public FilterChoice(){Height=40;Width=128;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;AccessibleRole=AccessibleRole.ButtonMenu;Cursor=Cursors.Hand;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
        public void ApplyTheme(ThemePalette theme){Theme=theme;Invalidate();}
        protected override void OnClick(EventArgs e){ContextMenuStrip menu=new ContextMenuStrip();for(int i=0;i<Items.Count;i++){int index=i;ToolStripMenuItem item=new ToolStripMenuItem(Items[i]){Checked=i==Selected};item.Click+=delegate{SelectedIndex=index;};menu.Items.Add(item);}menu.Closed+=delegate{menu.Dispose();};menu.Show(this,new Point(0,Height));base.OnClick(e);}
        protected override void OnPaint(PaintEventArgs e){UiPaint.Background(e,ClientRectangle,BackColor);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;UiPaint.Fill(e.Graphics,new RectangleF(.5f,.5f,Width-1,Height-1),9,Theme.Surface);UiPaint.Stroke(e.Graphics,new RectangleF(.5f,.5f,Width-1,Height-1),9,Theme.Border);UiPaint.Text(e.Graphics,Text,Font,new Rectangle(10,0,Width-30,Height),Theme.Text,TextFormatFlags.NoPrefix|TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);using(Pen p=new Pen(Theme.Muted,1.5f))e.Graphics.DrawLines(p,new[]{new Point(Width-18,Height/2-2),new Point(Width-14,Height/2+2),new Point(Width-10,Height/2-2)});if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(ClientRectangle,-5,-5),Theme.Text,Theme.Surface);}
    }
    internal sealed class SearchField:Panel,IThemed {
        private readonly TextBox Editor;private ThemePalette Theme=new ThemePalette(190);
        internal SearchField(TextBox editor,string purpose){Editor=editor;Width=editor.Width;Height=40;Padding=new Padding(10,9,10,8);Margin=new Padding(0,0,8,0);TabStop=false;AccessibleName=purpose;Editor.AccessibleName=purpose;Editor.BorderStyle=BorderStyle.None;Editor.Dock=DockStyle.Fill;Editor.Margin=new Padding(0);Controls.Add(Editor);SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);Editor.GotFocus+=delegate{Invalidate();};Editor.LostFocus+=delegate{Invalidate();};MouseDown+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)Editor.Focus();};}
        public void ApplyTheme(ThemePalette theme){Theme=theme;BackColor=theme.Surface;Editor.BackColor=theme.Surface;Editor.ForeColor=theme.Text;Invalidate();}
        protected override void OnPaintBackground(PaintEventArgs e){UiPaint.Background(e,ClientRectangle,Parent==null?Theme.Page:Parent.BackColor);}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;UiPaint.Fill(e.Graphics,new RectangleF(.5f,.5f,Width-1,Height-1),9,Theme.Surface);UiPaint.Stroke(e.Graphics,new RectangleF(.5f,.5f,Width-1,Height-1),9,Editor.Focused?Theme.Accent:Theme.Border);}
    }
    internal sealed class QuietTextBox:TextBox {

        public QuietTextBox(){Multiline=true;ReadOnly=true;WordWrap=true;BorderStyle=BorderStyle.None;ScrollBars=ScrollBars.Vertical;}
    }

    internal sealed class PageDeck:Panel
    {
        internal readonly System.Collections.Generic.List<Panel> TabPages=new System.Collections.Generic.List<Panel>();
        private int Index=-1;
        internal event EventHandler SelectedIndexChanged;
        public PageDeck(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);Margin=new Padding(0);}
        protected override void ScaleControl(SizeF factor,BoundsSpecified specified){foreach(Panel page in TabPages)if(page.Parent==null)page.Scale(factor);base.ScaleControl(factor,specified);}
        protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);foreach(Panel page in TabPages)if(page.Parent==null)page.Font=Font;}
        internal void AddPage(Panel page){page.Dock=DockStyle.Fill;TabPages.Add(page);if(Index<0)SelectedIndex=0;}
        internal int SelectedIndex{get{return Index;}set{
            if(value<0||value>=TabPages.Count)throw new ArgumentOutOfRangeException("value");if(value==Index)return;
            SuspendLayout();try{if(Index>=0){TabPages[Index].Visible=false;Controls.Remove(TabPages[Index]);}Index=value;Panel next=TabPages[value];Controls.Add(next);next.Visible=true;next.BringToFront();}finally{ResumeLayout(true);}
            if(IsHandleCreated)EnsureHandles(TabPages[value]);
            Invalidate(true);if(SelectedIndexChanged!=null)SelectedIndexChanged(this,EventArgs.Empty);
        }}
        private static void EnsureHandles(Control control){GC.KeepAlive(control.Handle);foreach(Control child in control.Controls)EnsureHandles(child);}
        protected override void Dispose(bool disposing){if(disposing)foreach(Panel page in TabPages)if(!page.IsDisposed)page.Dispose();base.Dispose(disposing);}
    }
}
