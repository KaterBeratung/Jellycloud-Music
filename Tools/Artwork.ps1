# Draw the glowing note of the sign-in page and package the existing Jellycloud brand mark for Windows.
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
public class Mark {
    // Dieselbe Doppelnote wie im Logo (Koordinaten des 1024er-Symbols).
    static GraphicsPath Note() {
        var p=new GraphicsPath(FillMode.Winding);
        p.AddBezier(425,362,425,350,430,347,439,345);
        p.AddLine(439,345,742,286);
        p.AddBezier(742,286,754,284,760,290,760,302);
        p.AddLine(760,302,760,598);
        p.AddBezier(760,598,760,650,705,690,648,690);
        p.AddBezier(648,690,600,690,567,662,567,624);
        p.AddBezier(567,624,567,575,620,532,678,532);
        p.AddBezier(678,532,693,532,706,534,715,538);
        p.AddLine(715,538,715,402);
        p.AddLine(715,402,469,449);
        p.AddLine(469,449,469,652);
        p.AddBezier(469,652,469,705,415,744,358,744);
        p.AddBezier(358,744,310,744,277,716,277,679);
        p.AddBezier(277,679,277,628,330,587,388,587);
        p.AddBezier(388,587,402,587,414,589,425,593);
        p.CloseFigure();
        return p;
    }
    // Dreimal gemittelt ergibt einen weichen Schein (nahe an Gauss).
    static float[] Blur(float[] source,int n,int r) {
        float[] t=(float[])source.Clone(), o=new float[n*n];
        for(int pass=0;pass<3;pass++){
            for(int y=0;y<n;y++){float s=0;for(int x=-r;x<n+r;x++){if(x+r<n)s+=t[y*n+x+r];if(x-r-1>=0)s-=t[y*n+x-r-1];if(x>=0&&x<n)o[y*n+x]=s/(2*r+1);}}
            for(int x=0;x<n;x++){float s=0;for(int y=-r;y<n+r;y++){if(y+r<n)s+=o[(y+r)*n+x];if(y-r-1>=0)s-=o[(y-r-1)*n+x];if(y>=0&&y<n)t[y*n+x]=s/(2*r+1);}}
        }
        return t;
    }
    static void Over(ref double r,ref double g,ref double b,ref double a,double share,double lr,double lg,double lb) {
        // Die laufende Summe der Unschaerfe kann um Haaresbreite unter null rutschen.
        share=Math.Max(0,share);
        r=lr*share+r*(1-share); g=lg*share+g*(1-share); b=lb*share+b*(1-share); a=share+a*(1-share);
    }
    public static void Render(string path) {
        const int n=528;
        var shape=new float[n*n];
        using(var b=new Bitmap(n,n,PixelFormat.Format32bppArgb))
        using(var g=Graphics.FromImage(b)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            // Die Note fuellt gut 70 % der Breite, rundum bleibt Platz fuer den Schein.
            float k=n*.72f/483f;
            g.TranslateTransform(n/2f-518.5f*k,n/2f-514f*k); g.ScaleTransform(k,k);
            g.FillPath(Brushes.White,Note());
            var data=b.LockBits(new Rectangle(0,0,n,n),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            var px=new int[n*n]; Marshal.Copy(data.Scan0,px,0,n*n); b.UnlockBits(data);
            for(int i=0;i<n*n;i++)shape[i]=((uint)px[i]>>24)/255f;
        }
        float[] near=Blur(shape,n,3), mid=Blur(shape,n,10), far=Blur(shape,n,26);
        var result=new int[n*n];
        for(int i=0;i<n*n;i++){
            // Von aussen nach innen uebereinander: weiter Schein, naher Schein, weisse Kante, Note.
            double r=0,g=0,b=0,a=0;
            Over(ref r,ref g,ref b,ref a,Math.Min(1,far[i]*1.5)*.55,112,92,230);
            Over(ref r,ref g,ref b,ref a,Math.Min(1,mid[i]*1.4)*.75,148,122,255);
            Over(ref r,ref g,ref b,ref a,Math.Min(1,near[i]*1.2)*.6,255,255,255);
            Over(ref r,ref g,ref b,ref a,shape[i],255,255,255);
            if(a>0){r/=a;g/=a;b/=a;}
            result[i]=Color.FromArgb((int)Math.Round(a*255),(int)Math.Min(255,r),(int)Math.Min(255,g),(int)Math.Min(255,b)).ToArgb();
        }
        using(var b=new Bitmap(n,n,PixelFormat.Format32bppArgb)){
            var data=b.LockBits(new Rectangle(0,0,n,n),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            Marshal.Copy(result,0,data.Scan0,n*n);b.UnlockBits(data);
            b.Save(path,ImageFormat.Png);
        }
    }
}
'@
$dir=Join-Path (Split-Path $PSScriptRoot -Parent) 'Assets'
[Mark]::Render("$dir\Note.png")
$source=[Drawing.Image]::FromFile("$dir\Jellycloud.png")
$ico=[IO.BinaryWriter]::new([IO.File]::Create("$dir\Jellycloud.ico"))
$sizes=@(16,24,32,48,64,128,256)
$ico.Write([uint16]0)
$ico.Write([uint16]1)
$ico.Write([uint16]$sizes.Count)
$offset=6+16*$sizes.Count
$all=@()
foreach ($size in $sizes){
    $bmp=[Drawing.Bitmap]::new($size,$size)
    $g=[Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode='HighQualityBicubic'
    $g.DrawImage($source,0,0,$size,$size)
    $g.Dispose()
    $mem=[IO.MemoryStream]::new()
    $bmp.Save($mem,[Drawing.Imaging.ImageFormat]::Png)
    $all+=,$mem.ToArray()
    $ico.Write([byte]($size%256))
    $ico.Write([byte]($size%256))
    $ico.Write([uint16]0)
    $ico.Write([uint16]1)
    $ico.Write([uint16]32)
    $ico.Write([int]$mem.Length)
    $ico.Write([int]$offset)
    $offset+=$mem.Length
    $mem.Dispose()
    $bmp.Dispose()
}
foreach($bytes in $all){$ico.Write([byte[]]$bytes)}
$ico.Dispose()
$source.Dispose()
