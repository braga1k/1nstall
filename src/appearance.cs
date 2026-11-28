using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

// The opening and the main UI paint the same canvas, including its ambient fields.
public static class OneInstallAppearance {
    public sealed class Preferences {
        public bool Light, Accent=true, Effects=true;
        public Color Color;
    }
    static Color Hex(string value) { return (Color)ColorConverter.ConvertFromString(value); }
    static Color Mix(Color a,Color b,double amount) {
        return Color.FromRgb(Convert.ToByte(a.R*(1-amount)+b.R*amount),Convert.ToByte(a.G*(1-amount)+b.G*amount),Convert.ToByte(a.B*(1-amount)+b.B*amount));
    }
    static Color Gray(Color color) {
        byte value=Convert.ToByte(.2126*color.R+.7152*color.G+.0722*color.B);
        return Color.FromArgb(color.A,value,value,value);
    }
    static double Linear(byte value) { double c=value/255.0; return c<=.04045?c/12.92:Math.Pow((c+.055)/1.055,2.4); }
    static double Luminance(Color c) { return .2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B); }
    public static Preferences Read() {
        var result=new Preferences(); string theme="System";
        try {
            string path=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"1nstall","settings.json");
            if(new FileInfo(path).Length<=8192) {
                var settings=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(path));
                object value;
                if(settings!=null && settings.TryGetValue("Theme",out value) && value is string) theme=(string)value;
                if(settings!=null && settings.TryGetValue("WindowsAccent",out value) && value is bool) result.Accent=(bool)value;
            }
        } catch(IOException) { } catch(UnauthorizedAccessException) { } catch(ArgumentException) { } catch(InvalidOperationException) { }
        using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            result.Light=theme=="Light" || theme!="Dark" && key!=null && object.Equals(key.GetValue("AppsUseLightTheme"),1);
        var glass=SystemParameters.WindowGlassColor;
        result.Color=Color.FromRgb(glass.R,glass.G,glass.B);
        try {
            var type=Type.GetType("Windows.UI.ViewManagement.UISettings, Windows.UI.ViewManagement, ContentType=WindowsRuntime",true);
            var settings=Activator.CreateInstance(type);
            var method=type.GetMethod("GetColorValue");
            object color=method.Invoke(settings,new[]{Enum.Parse(method.GetParameters()[0].ParameterType,"Accent")});
            var ct=color.GetType();
            result.Color=Color.FromRgb((byte)ct.GetProperty("R").GetValue(color,null),(byte)ct.GetProperty("G").GetValue(color,null),(byte)ct.GetProperty("B").GetValue(color,null));
            result.Effects=(bool)type.GetProperty("AdvancedEffectsEnabled").GetValue(settings,null);
        } catch { /* The same WindowGlassColor fallback as the main UI on older Windows. */ }
        result.Effects &= !SystemParameters.HighContrast;
        if(!result.Accent) result.Color=Hex(result.Light?"#282828":"#D0D0D0");
        return result;
    }
    // Triangular-PDF Interleaved Gradient Noise breaks 8-bit bands without variance modulation.
    static double Ign(int x,int y) {
        double t=0.06711056*x+0.00583715*y;
        t-=Math.Floor(t);
        double v=52.9829189*t;
        return v-Math.Floor(v);
    }
    static double Tpdf(int x,int y) { return Ign(x,y)+Ign(x+17,y+31)-0.5; }
    static byte ClampByte(int value) { return value<=0?(byte)0:value>=255?(byte)255:(byte)value; }
    struct Stop { public double Offset, A, R, G, B; }
    static Stop[] OrderedStops(GradientStopCollection source) {
        var list=new Stop[source.Count];
        for(int i=0;i<source.Count;i++) {
            GradientStop s=source[i]; Color c=s.Color;
            list[i]=new Stop { Offset=s.Offset, A=c.A, R=c.R, G=c.G, B=c.B };
        }
        Array.Sort(list,delegate(Stop a,Stop b) { return a.Offset.CompareTo(b.Offset); });
        return list;
    }
    static void SampleStops(Stop[] stops,double t,out double a,out double r,out double g,out double b) {
        if(stops.Length==0) { a=r=g=b=0; return; }
        if(t<=stops[0].Offset || stops.Length==1) { Stop s=stops[0]; a=s.A; r=s.R; g=s.G; b=s.B; return; }
        int last=stops.Length-1;
        if(t>=stops[last].Offset) { Stop s=stops[last]; a=s.A; r=s.R; g=s.G; b=s.B; return; }
        for(int i=0;i<last;i++) {
            double o0=stops[i].Offset, o1=stops[i+1].Offset;
            if(t<=o1) {
                double f=o1>o0?(t-o0)/(o1-o0):0;
                Stop s0=stops[i], s1=stops[i+1];
                a=s0.A+(s1.A-s0.A)*f; r=s0.R+(s1.R-s0.R)*f; g=s0.G+(s1.G-s0.G)*f; b=s0.B+(s1.B-s0.B)*f;
                return;
            }
        }
        Stop end=stops[last]; a=end.A; r=end.R; g=end.G; b=end.B;
    }
    static BitmapSource ToBitmap(byte[] pixels,int width,int height,double dpiX,double dpiY) {
        var bitmap=BitmapSource.Create(width,height,dpiX,dpiY,PixelFormats.Pbgra32,null,pixels,width*4);
        bitmap.Freeze();
        return bitmap;
    }
    static void WriteDithered(byte[] pixels,int offset,double a,double r,double g,double b,int x,int y) {
        double af=a*(1.0/255.0);
        double d=Tpdf(x,y);
        int qa=ClampByte((int)Math.Floor(a+d));
        int qr=ClampByte((int)Math.Floor(r*af+d));
        int qg=ClampByte((int)Math.Floor(g*af+d));
        int qb=ClampByte((int)Math.Floor(b*af+d));
        if(qr>qa) qr=qa; if(qg>qa) qg=qa; if(qb>qa) qb=qa;
        pixels[offset]=(byte)qb; pixels[offset+1]=(byte)qg; pixels[offset+2]=(byte)qr; pixels[offset+3]=(byte)qa;
    }
    // 1:1 physical-pixel tiled film dither (white alpha 0..3 in dark mode, black alpha 0..3 in light
    // mode) breaks post-compositing 8-bit bands on moving hover lights and glass layers with zero
    // effect on crisp text.
    static BitmapSource darkDitherTile, lightDitherTile;
    static BitmapSource DitherTile(bool light) {
        if(light && lightDitherTile!=null) return lightDitherTile;
        if(!light && darkDitherTile!=null) return darkDitherTile;
        const int size=128;
        var pixels=new byte[size*size*4];
        for(int y=0;y<size;y++) {
            int row=y*size*4;
            for(int x=0;x<size;x++) {
                int a=Ign(x,y)>=0.5?1:0;
                byte rgb=light?(byte)0:(byte)a;
                int o=row+x*4;
                pixels[o]=rgb; pixels[o+1]=rgb; pixels[o+2]=rgb; pixels[o+3]=(byte)a;
            }
        }
        var tile=ToBitmap(pixels,size,size,96,96);
        if(light) lightDitherTile=tile; else darkDitherTile=tile;
        return tile;
    }
    static void UpdateDitherOverlay(Window window,bool light) {
        var surface=window.FindName("WindowSurface") as Grid;
        if(surface==null) return;
        Border overlay=null;
        for(int i=0;i<surface.Children.Count;i++) {
            var child=surface.Children[i] as Border;
            if(child!=null && Equals(child.Tag,"DitherOverlay")) { overlay=child; break; }
        }
        if(overlay==null) {
            overlay=new Border { Tag="DitherOverlay", IsHitTestVisible=false, SnapsToDevicePixels=true };
            Panel.SetZIndex(overlay,8);
            RenderOptions.SetBitmapScalingMode(overlay,BitmapScalingMode.NearestNeighbor);
            surface.Children.Add(overlay);
        }
        if(SystemParameters.HighContrast) { overlay.Visibility=Visibility.Collapsed; return; }
        double scaleX,scaleY; GetDpi(window,out scaleX,out scaleY);
        var brush=new ImageBrush(DitherTile(light)) {
            TileMode=TileMode.Tile,
            ViewportUnits=BrushMappingMode.Absolute,
            Viewport=new Rect(0,0,128.0/scaleX,128.0/scaleY),
            Stretch=Stretch.Fill
        };
        brush.Freeze();
        overlay.Background=brush;
        overlay.Visibility=Visibility.Visible;
    }
    // Renders a WPF LinearGradientBrush or RadialGradientBrush in floating-point with IGN dithering.
    public static Brush Dither(GradientBrush brush,int width,int height) {
        if(brush==null || brush.GradientStops.Count==0) return brush;
        int w=Math.Max(2,width), h=Math.Max(2,height);
        var stops=OrderedStops(brush.GradientStops);
        var pixels=new byte[w*h*4];
        var linear=brush as LinearGradientBrush;
        if(linear!=null) {
            double sx=linear.StartPoint.X, sy=linear.StartPoint.Y;
            double dx=linear.EndPoint.X-sx, dy=linear.EndPoint.Y-sy;
            double len2=dx*dx+dy*dy;
            double invLen2=len2>1e-9?1.0/len2:0.0;
            double invW=1.0/w, invH=1.0/h;
            Parallel.For(0,h,delegate(int y) {
                double v=(y+0.5)*invH-sy;
                double vTerm=v*dy;
                int row=y*w*4;
                for(int x=0;x<w;x++) {
                    double u=(x+0.5)*invW-sx;
                    double t=(u*dx+vTerm)*invLen2;
                    if(t<0) t=0; else if(t>1) t=1;
                    double a,r,g,b; SampleStops(stops,t,out a,out r,out g,out b);
                    WriteDithered(pixels,row+x*4,a,r,g,b,x,y);
                }
            });
        } else {
            var radial=brush as RadialGradientBrush;
            if(radial==null) return brush;
            double cx=radial.Center.X, cy=radial.Center.Y;
            double invRx=radial.RadiusX>1e-6?1.0/radial.RadiusX:0.0;
            double invRy=radial.RadiusY>1e-6?1.0/radial.RadiusY:0.0;
            double invW=1.0/w, invH=1.0/h;
            Parallel.For(0,h,delegate(int y) {
                double dy=((y+0.5)*invH-cy)*invRy;
                double dy2=dy*dy;
                int row=y*w*4;
                for(int x=0;x<w;x++) {
                    double dx=((x+0.5)*invW-cx)*invRx;
                    double r2=dx*dx+dy2;
                    double t=r2>=1.0?1.0:Math.Sqrt(r2);
                    double a,r,g,b; SampleStops(stops,t,out a,out r,out g,out b);
                    WriteDithered(pixels,row+x*4,a,r,g,b,x,y);
                }
            });
        }
        var image=new ImageBrush(ToBitmap(pixels,w,h,96,96)) { Stretch=Stretch.Fill };
        image.Freeze();
        return image;
    }
    // Renders a centred radial glow bitmap (r=0 at centre, r=1 at edges) for movable reflections.
    public static BitmapSource DitherRadialBitmap(GradientStopCollection source,int width,int height) {
        int w=Math.Max(2,width), h=Math.Max(2,height);
        var stops=OrderedStops(source);
        var pixels=new byte[w*h*4];
        double invRx=2.0/w, invRy=2.0/h;
        Parallel.For(0,h,delegate(int y) {
            double dy=(y+0.5)*invRy-1.0;
            double dy2=dy*dy;
            int row=y*w*4;
            for(int x=0;x<w;x++) {
                double dx=(x+0.5)*invRx-1.0;
                double r2=dx*dx+dy2;
                if(r2>=1.0) continue;
                double a,r,g,b; SampleStops(stops,Math.Sqrt(r2),out a,out r,out g,out b);
                WriteDithered(pixels,row+x*4,a,r,g,b,x,y);
            }
        });
        return ToBitmap(pixels,w,h,96,96);
    }
    static Brush LightBackground(bool accent,Color color,int width,int height) {
        var brush=new LinearGradientBrush { StartPoint=new Point(0,0),EndPoint=new Point(.8,1) };
        var colors=new[]{"#EBEDF2","#E0E4EB","#D0D7E0"}; var offsets=new[]{0,.45,1};
        for(int i=0;i<colors.Length;i++) brush.GradientStops.Add(new GradientStop(accent?Mix(Hex(colors[i]),color,.025):Gray(Hex(colors[i])),offsets[i]));
        return Dither(brush,width,height);
    }
    public static Brush Background(bool light,bool accent,Color color,bool native) {
        if(SystemParameters.HighContrast) return SystemColors.WindowBrush;
        if(light) return LightBackground(accent,color,1024,768);
        // A neutral near-black with a trace of the accent, as the light canvas has.
        var background=Mix(Hex("#0B0B0D"),color,.015);
        if(!accent) background=Gray(background);
        background.A=(byte)(native && accent?224:255);
        return new SolidColorBrush(background);
    }
    sealed class AmbientState {
        public Window Window;
        public Grid Ambient;
        public Image Surface;
        public DispatcherTimer ResizeTimer;
        public bool Light, Accent, Effects, Native;
        public Color Color;
        public int LastW, LastH;
    }
    static double[] AlphaLut(byte[] alphas,double[] offsets) {
        const int size=1024;
        var lut=new double[size+1];
        for(int k=0;k<=size;k++) {
            double r=Math.Sqrt((double)k/size);
            double a=0;
            for(int i=0;i<offsets.Length-1;i++) {
                if(r<=offsets[i+1]) {
                    double f=offsets[i+1]>offsets[i]?(r-offsets[i])/(offsets[i+1]-offsets[i]):0;
                    a=(alphas[i]+(alphas[i+1]-alphas[i])*f)*(1.0/255.0);
                    break;
                }
            }
            lut[k]=a;
        }
        return lut;
    }
    static readonly double[] FieldLut1=AlphaLut(new byte[]{192,96,0},new[]{0,.4,1});
    static readonly double[] FieldLut2=AlphaLut(new byte[]{149,53,0},new[]{0,.55,1});
    static readonly double[] FieldLut3=AlphaLut(new byte[]{101,0},new double[]{0,1});
    static void GetDpi(Visual visual,out double scaleX,out double scaleY) {
        scaleX=1.0; scaleY=1.0;
        var source=PresentationSource.FromVisual(visual);
        if(source!=null && source.CompositionTarget!=null) {
            Matrix m=source.CompositionTarget.TransformToDevice;
            if(m.M11>0) scaleX=m.M11;
            if(m.M22>0) scaleY=m.M22;
        }
    }
    static Color AmbientTint(int number,bool light,bool accent,Color color) {
        Color tint;
        if(light) { tint=Hex(number==2?"#A6BAC6":"#B1A5CA"); if(accent) tint=Mix(tint,color,.16); }
        else {
            // Grey lights with a little of the accent, as in the light theme: no second hue.
            tint=Hex(number==2?"#7A7A7A":"#9B9B9B"); if(accent) tint=Mix(tint,color,.06);
            for(int i=0;i<20 && Luminance(tint)>.10;i++) tint=Mix(tint,Colors.Black,.08);
        }
        return accent?tint:Gray(tint);
    }
    static void RenderAmbient(AmbientState state) {
        double dipW=state.Ambient.ActualWidth>1?state.Ambient.ActualWidth:(state.Window.ActualWidth>1?state.Window.ActualWidth:state.Window.Width);
        double dipH=state.Ambient.ActualHeight>1?state.Ambient.ActualHeight:(state.Window.ActualHeight>1?state.Window.ActualHeight:state.Window.Height);
        if(double.IsNaN(dipW) || dipW<2) dipW=1240;
        if(double.IsNaN(dipH) || dipH<2) dipH=840;
        double scaleX,scaleY; GetDpi(state.Window,out scaleX,out scaleY);
        int pw=(int)Math.Round(dipW*scaleX), ph=(int)Math.Round(dipH*scaleY);
        // Cap pixel count so ultra-wide/4K resizes stay fast while keeping dither crisp.
        const int maxDim=2048;
        if(pw>maxDim || ph>maxDim) {
            double shrink=Math.Min((double)maxDim/pw,(double)maxDim/ph);
            pw=Math.Max(2,(int)Math.Round(pw*shrink)); ph=Math.Max(2,(int)Math.Round(ph*shrink));
            scaleX=pw/dipW; scaleY=ph/dipH;
        }
        state.LastW=pw; state.LastH=ph;
        if(state.Light && !SystemParameters.HighContrast) {
            state.Window.Resources["WindowFill"]=LightBackground(state.Accent,state.Color,pw,ph);
        }
        if(!state.Effects || SystemParameters.HighContrast) return;
        Color t1=AmbientTint(1,state.Light,state.Accent,state.Color);
        Color t2=AmbientTint(2,state.Light,state.Accent,state.Color);
        Color t3=AmbientTint(3,state.Light,state.Accent,state.Color);
        double r1=t1.R, g1=t1.G, b1=t1.B;
        double r2=t2.R, g2=t2.G, b2=t2.B;
        double r3=t3.R, g3=t3.G, b3=t3.B;
        // Exact field centres and radii in DIPs matching the original three ellipses.
        double cx1=95.0, cy1=130.0, invRx1=1.0/525.0, invRy1=1.0/500.0;
        double cx2=dipW-50.0, cy2=dipH, invRx2=1.0/550.0, invRy2=1.0/450.0;
        double cx3=dipW*0.5+40.0, cy3=dipH*0.5-85.0, invRx3=1.0/425.0, invRy3=1.0/325.0;
        // Bake overall ambient opacity into floating-point before dithering so no bit depth is lost.
        double master=state.Light?.7:state.Native?.5:1.0;
        double invScaleX=1.0/scaleX, invScaleY=1.0/scaleY;
        var pixels=new byte[pw*ph*4];
        Parallel.For(0,ph,delegate(int py) {
            double y=(py+0.5)*invScaleY;
            double dy1=(y-cy1)*invRy1, dy1Sq=dy1*dy1;
            double dy2=(y-cy2)*invRy2, dy2Sq=dy2*dy2;
            double dy3=(y-cy3)*invRy3, dy3Sq=dy3*dy3;
            int row=py*pw*4;
            for(int px=0;px<pw;px++) {
                double x=(px+0.5)*invScaleX;
                double dstR=0, dstG=0, dstB=0, dstA=0;
                if(dy1Sq<1.0) {
                    double dx=(x-cx1)*invRx1, d2=dx*dx+dy1Sq;
                    if(d2<1.0) {
                        double a=FieldLut1[(int)(d2*1024.0)];
                        dstR=r1*a; dstG=g1*a; dstB=b1*a; dstA=a;
                    }
                }
                if(dy2Sq<1.0) {
                    double dx=(x-cx2)*invRx2, d2=dx*dx+dy2Sq;
                    if(d2<1.0) {
                        double a=FieldLut2[(int)(d2*1024.0)], inv=1.0-a;
                        dstR=r2*a+dstR*inv; dstG=g2*a+dstG*inv; dstB=b2*a+dstB*inv; dstA=a+dstA*inv;
                    }
                }
                if(dy3Sq<1.0) {
                    double dx=(x-cx3)*invRx3, d2=dx*dx+dy3Sq;
                    if(d2<1.0) {
                        double a=FieldLut3[(int)(d2*1024.0)], inv=1.0-a;
                        dstR=r3*a+dstR*inv; dstG=g3*a+dstG*inv; dstB=b3*a+dstB*inv; dstA=a+dstA*inv;
                    }
                }
                if(dstA<=0) continue;
                double d=Tpdf(px,py);
                int qa=ClampByte((int)Math.Floor(dstA*master*255.0+d));
                int qr=ClampByte((int)Math.Floor(dstR*master+d));
                int qg=ClampByte((int)Math.Floor(dstG*master+d));
                int qb=ClampByte((int)Math.Floor(dstB*master+d));
                if(qr>qa) qr=qa; if(qg>qa) qg=qa; if(qb>qa) qb=qa;
                int o=row+px*4;
                pixels[o]=(byte)qb; pixels[o+1]=(byte)qg; pixels[o+2]=(byte)qr; pixels[o+3]=(byte)qa;
            }
        });
        state.Surface.Source=ToBitmap(pixels,pw,ph,96.0*scaleX,96.0*scaleY);
        UpdateDitherOverlay(state.Window,state.Light);
    }
    public static void Apply(Window window,bool light,bool accent,Color color,bool effects,bool native) {
        window.Resources["WindowFill"]=Background(light,accent,color,native);
        window.Resources["OpaqueWindowFill"]=Background(light,accent,color,false);
        var ambient=(Grid)window.FindName("AmbientLight");
        var state=ambient.Tag as AmbientState;
        if(state==null) {
            var surface=new Image { Stretch=Stretch.Fill, SnapsToDevicePixels=true, IsHitTestVisible=false };
            RenderOptions.SetBitmapScalingMode(surface,BitmapScalingMode.NearestNeighbor);
            ambient.Children.Clear();
            ambient.Children.Add(surface);
            state=new AmbientState { Window=window, Ambient=ambient, Surface=surface };
            state.ResizeTimer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(80) };
            state.ResizeTimer.Tick+=delegate { state.ResizeTimer.Stop(); RenderAmbient(state); };
            window.Closed+=delegate { state.ResizeTimer.Stop(); };
            ambient.SizeChanged+=delegate {
                if(state.Ambient.ActualWidth<2 || state.Ambient.ActualHeight<2) return;
                double sx,sy; GetDpi(state.Window,out sx,out sy);
                int nw=(int)Math.Round(state.Ambient.ActualWidth*sx), nh=(int)Math.Round(state.Ambient.ActualHeight*sy);
                if(Math.Abs(nw-state.LastW)<=1 && Math.Abs(nh-state.LastH)<=1) return;
                state.ResizeTimer.Stop(); state.ResizeTimer.Start();
            };
            ambient.Tag=state;
        }
        state.Light=light; state.Accent=accent; state.Color=color; state.Effects=effects; state.Native=native;
        ambient.Opacity=1.0;
        ambient.Visibility=effects && !SystemParameters.HighContrast?Visibility.Visible:Visibility.Collapsed;
        UpdateDitherOverlay(window,light);
        RenderAmbient(state);
    }
}
