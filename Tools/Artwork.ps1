# Generate the record illustration and package the existing Jellycloud brand mark for Windows.
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
public class Vinyl {
    static double bell(double x) {return Math.Exp(-x*x);}
    static int c(double v) { return (int)Math.Max(0, Math.Min(255,v)); }
    static double sq(double x) {return x*x;}
    public static void Render(string path) {
        const int n=1600;
        var pixels=new int[n*n]; var rnd=new Random(3);
        for(int j=0;j<n;j++)for(int i=0;i<n;i++){
            double x=(i-n*.5)/n,y=(j-n*.5)/n, r=Math.Sqrt(x*x+y*y), a=Math.Atan2(y,x);
            double u=x+y*.32, v=y-x*.32;
            double ind=bell((r-.32)*5.3),blue=bell((v-.19)*4)*ind,pink=bell((u+.22)*3)*ind;
            double R=14+ind*43+pink*68,G=14+ind*26+blue*35,B=20+ind*106+blue*92;
            double noise=5*(rnd.NextDouble()-.5);
            for (int k=0;k<2;k++){
              double h=v-.1*Math.Sin(8*u+k*2.7)+.032;
              double width=.035+.17*sq(Math.Sin(u*6+k));
              double t=h/width;
              if(Math.Abs(t)<1){
                double l=Math.Pow(Math.Max(0,Math.Cos(92*t)),8)*Math.Pow(1-t*t,1.3);
                R+=l*78;G+=l*56;B+=l*84;
              }
            }
            if(r<.338) {
                double d=r/.338;
                double f=Math.Abs(Math.Sin(a+.92));
                double light=bell(f*3)*.65+bell(f*8)*.35+bell(Math.Cos(a+.75)*6)*.18;
                double ring=4*Math.Cos(1260*d)+2*Math.Cos(731*d)+2*Math.Sin(320*d);
                if (d>.969||d<.385||Math.Abs(Math.Sin(18*d))<.055)ring=-4;
                double rim=bell((d-.994)*270)+.3*bell((d-.973)*370)+.2*bell((d-.367)*410);
                double l=(light*70+ring*(1+light*2)+rim*105);
                R=13+l*.89+pink*14;G=12+l*.87+blue*4;B=20+l*1.14+ind*11+blue*18;
                if(d<.322){
                    double gl=bell((v+Math.Sin(23*u)*.017)*24),hot=bell((u+.055)*10)*bell((v+.04)*15);
                    R=105+120*hot+58*gl+530*v;G=63+59*gl+58*hot;B=247-90*hot;
                    if(d<.023){R=14;G=12;B=20;}
                    if(Math.Abs(d-.025)<.002||Math.Abs(d-.30)<.0015){R+=65;G+=65;B+=65;}
                }
            }
            double mix=Math.Min(1,Math.Max(0,(.5-r)*5.9));mix=mix*mix*(3-2*mix);
            pixels[j*n+i]=Color.FromArgb(c(14+(R-14+noise)*mix),c(14+(G-14+noise)*mix),c(20+(B-20+noise)*mix)).ToArgb();
        }
        using(var b=new Bitmap(n,n)){
            var data=b.LockBits(new Rectangle(0,0,n,n),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            Marshal.Copy(pixels,0,data.Scan0,n*n);b.UnlockBits(data);
            b.Save(path,ImageFormat.Png);
        }
    }
}
'@
$dir=Join-Path $PSScriptRoot '..\Assets'
[Vinyl]::Render("$dir\Vinyl.png")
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
