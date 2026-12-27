# Original abstract artwork for entries without an embedded cover.
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
public class Sleeves {
  static int channel(double x){return (int)Math.Min(255,Math.Max(0,x));}
  static double clamp(double x){return Math.Max(0,Math.Min(1,x));}
  public static void Draw(string dir) {
    string[] colors={"27182C E66754 FFE7A7","021D29 009895 BCFFD9","191C45 7660EC FFD5FC","391116 E43341 FFAA53","0F142D 316ED5 D8F3FF","241433 B73976 FFE2BA","082F31 6DA83F FCFFA0","2B231F 9B765D F5E3CD"};
    int n=600;
    for(int k=0;k<8;k++){
      var p=new int[n*n]; var rnd=new Random(27+k);
      var palette=Array.ConvertAll(colors[k].Split(' '),c=>ColorTranslator.FromHtml("#"+c));
      for(int y=0;y<n;y++) for(int x=0;x<n;x++){
        double u=(x-300)/300.0,v=(y-300)/300.0,a=Math.Atan2(v,u),r=Math.Sqrt(u*u+v*v);
        double h=.45-.4*v;
        if(k%4==0){
          h=.42+.31*v;
          if(Math.Sqrt((u-.17)*(u-.17)+(v+.23)*(v+.23))<.42)h=.97-.12*v;
          for(int i=0;i<6;i++) {
            double b=.025+.14*i+.11*Math.Sin(4*u+2.6*i)+.055*Math.Cos(8*u+i);
            if(v>b)h=.5-.073*i-.31*(v-b)+.02*Math.Cos(82*u+4*i);
          }
          if(k==4)h=.07+Math.Pow(clamp(h),1.5);
        } else if(k%4==1){
          double z=u+v*.49+.18*Math.Sin(4*v+k)+.24*Math.Cos(2*v);
          h=.08+.72*Math.Exp(-3*z*z)+.19*Math.Sin(33*z+6*v)*Math.Exp(-2*z*z);
          if(k==5)h=.14+.67*Math.Abs(Math.Sin(4*r+1.6*a))+.13*Math.Sin(160*r+42*a);
        } else if(k%4==2){
          h=.13+.33*Math.Sin(3*u-3*v)+.19*v;
          if(r<.79)h=.56+.25*Math.Cos(5*r-2*a)+.14*Math.Cos(137*r-7*a)+.13*v;
          if(k==6)h=.48+.34*Math.Cos(7*u+2*Math.Sin(4*v))+.12*Math.Cos(45*v+10*u);
        } else {
          h=.14+.69*(.5+.5*Math.Sin(4*u+4*v+3*Math.Sin(3*v)))+.13*Math.Sin(42*v+3*Math.Sin(8*u));
          if(k==7) h=.08+.8*Math.Abs(Math.Cos(6*a+3*r))*(1-r*.6);
        }
        h=clamp(h)*2;
        var c1=palette[h<=1?0:1];var c2=palette[h<=1?1:2];if(h>1)h--;
        double grain=(rnd.NextDouble()-.5)*24;
        p[y*n+x]=Color.FromArgb(channel(c1.R+(c2.R-c1.R)*h+grain),channel(c1.G+(c2.G-c1.G)*h+grain),channel(c1.B+(c2.B-c1.B)*h+grain)).ToArgb();
      }
      using(var b=new Bitmap(n,n)){
        var d=b.LockBits(new Rectangle(0,0,n,n),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
        Marshal.Copy(p,0,d.Scan0,n*n);b.UnlockBits(d);b.Save(dir+"\\Sleeve"+k+".jpg", ImageFormat.Jpeg);
      }
    }
  }
}
'@
[Sleeves]::Draw((Resolve-Path "$PSScriptRoot\..\Assets").Path)
