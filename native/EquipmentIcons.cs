using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TorchBuild {
partial class Planner : Window {
    sealed class EquipmentIcons {
        public readonly Dictionary<string,int> Map;
        readonly ZipArchive archive;
        readonly Dictionary<int,BitmapSource> decoded=new Dictionary<int,BitmapSource>();
        public EquipmentIcons(string resource="items.zip"){
            archive=new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream(resource), ZipArchiveMode.Read);
            using(var sr=new StreamReader(archive.GetEntry("icons.json").Open())){
                var data=Storage.Json.Deserialize<Dictionary<string,object>>(sr.ReadToEnd());
                Map=Storage.Json.ConvertToType<Dictionary<string,int>>(data["map"]);
            }
        }
        public BitmapSource For(Item def){
            return Get(def.id);
        }
        public BitmapSource Get(string key){
            int index=Map[key];
            BitmapSource img;
            if(!decoded.TryGetValue(index,out img)){
                using(var entry=archive.GetEntry(index+".png").Open())
                using(var stream=new MemoryStream()){
                    entry.CopyTo(stream);stream.Position=0;
                    var bitmap=new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.StreamSource=stream;
                    bitmap.CacheOption=BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    img=decoded[index]=key.StartsWith("heroes")||key.StartsWith("active")||key.StartsWith("support")||key.StartsWith("passive")?bitmap:Fit(bitmap);
                }
            }
            return img;
        }
        // Frame the visible sprite in a square slot, leaving tall weapons intact.
        static BitmapSource Fit(BitmapSource source){
            var pixels=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
            int width=pixels.PixelWidth,height=pixels.PixelHeight;
            byte[] data=new byte[width*height*4];
            pixels.CopyPixels(data,width*4,0);
            int l=width,r=-1,t=height,b=-1;
            for(int y=0;y<height;y++)for(int x=0;x<width;x++){
                if(data[(y*width+x)*4+3]<25)continue;
                l=Math.Min(x,l);r=Math.Max(x,r);t=Math.Min(y,t);b=Math.Max(y,b);
            }
            if(l>r||t>b)return source;
            int pad=4;
            l=Math.Max(0,l-pad);t=Math.Max(0,t-pad);
            r=Math.Min(width,r+1+pad);b=Math.Min(height,b+1+pad);
            var visible=new CroppedBitmap(source,new Int32Rect(l,t,r-l,b-t));
            visible.Freeze();return visible;
        }
    }
    static readonly Lazy<EquipmentIcons> Icons=new Lazy<EquipmentIcons>(()=>new EquipmentIcons());
    Border GearPic(Gear gear,double side){
        if(gear.cachedUnique!=null)return new Border{Width=side,Height=side,Child=T("#",20,Gold,true),
            Background=Paint(Card),ToolTip=gear.cachedUnique.Provenance()};
        var item=gear.Source(db);
        // Version 1 allowed free-form names without an item identifier.
        if(item==null)item=db.items.Values.FirstOrDefault(x=>x.name==gear.name);
        return item==null?Pic(Asset("gear",gear.art),side):ItemPic(item,side);
    }
    Border ItemPic(Item item,double side){
        var image=new Image{Source=Icons.Value.For(item),Stretch=Stretch.Uniform,Margin=new Thickness(2)};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        return new Border{
            Width=side,Height=side,CornerRadius=new CornerRadius(7),BorderThickness=new Thickness(1),
            BorderBrush=Paint(item.gold?"#AF7139":"#47566D"),VerticalAlignment=VerticalAlignment.Center,
            Background=new LinearGradientBrush(Color.FromRgb(14,18,26),
                item.gold?Color.FromRgb(69,43,23):Color.FromRgb(35,47,66),90),
            Child=image
        };
    }
}
}
