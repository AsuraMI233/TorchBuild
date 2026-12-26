using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Reflection;
using System.Globalization;
using Microsoft.Win32;
using Stats=System.Collections.Generic.Dictionary<string,double>;

namespace TorchBuild {
partial class Planner : Window {

    const string Bg="#10131A",Card="#191E28",Line="#303846",Soft="#A2ADBF",Ink="#F4F5FA",Gold="#FFA451",Green="#74DAA8",Red="#FF8880";
    static readonly Dictionary<string,Brush> brushes=new Dictionary<string,Brush>();
    static Brush Paint(string hex){
        if(!brushes.ContainsKey(hex)){var brush=(Brush)new BrushConverter().ConvertFromString(hex);brush.Freeze();brushes[hex]=brush;}
        return brushes[hex];
    }
    static TextBlock T(string s,double size=14,string color=Ink,bool bold=false){
        return new TextBlock{Text=s,FontSize=size,Foreground=Paint(color),TextWrapping=TextWrapping.Wrap,
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center};
    }
    static TControl Gap<TControl>(TControl el,double top=10,double right=0,double bottom=0,double left=0) where TControl:FrameworkElement{
        el.Margin=new Thickness(left,top,right,bottom);return el;
    }
    static Button B(object label,Action call,bool primary=false,bool chosen=false){
        var b=new Button{Content=label,HorizontalContentAlignment=HorizontalAlignment.Center};
        if(primary){b.Background=Paint(Gold);b.Foreground=Paint("#241507");b.BorderBrush=Paint(Gold);}
        else if(chosen){b.Background=Paint("#3B2A20");b.Foreground=Paint(Gold);b.BorderBrush=Paint("#A26030");}
        if(call!=null)b.Click+=(s,e)=>call();
        return b;
    }
    static Button Flat(object content,Action click,bool focus=false){
        var b=B(content,click,false,focus);
        if(!focus){b.Background=Brushes.Transparent;b.BorderBrush=Brushes.Transparent;}
        return b;
    }
    static Button Tile(UIElement content,Action click,bool chosen=false){
        var b=B(content,click,false,chosen);
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        if(!chosen)b.Background=Paint("#141923");
        b.Padding=new Thickness(10);
        return b;
    }
    static StackPanel Stack(params UIElement[] elements){
        var p=new StackPanel();
        foreach(var el in elements)if(el!=null)p.Children.Add(el);
        return p;
    }
    static StackPanel Row(params UIElement[] elements){
        var p=Stack(elements);p.Orientation=Orientation.Horizontal;p.VerticalAlignment=VerticalAlignment.Center;return p;
    }
    static Border Box(UIElement el,double pad=18,string color=Card,double rad=12){
        return new Border{Child=el,Padding=new Thickness(pad),CornerRadius=new CornerRadius(rad),Background=Paint(color),BorderBrush=Paint(Line),BorderThickness=new Thickness(1)};
    }
    static Grid Col(double[] widths,params UIElement[] elements){
        Grid g=new Grid();
        for(int i=0;i<widths.Length;i++){
            double w=widths[i];
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?GridLength.Auto:w<0?new GridLength(-w):new GridLength(w,GridUnitType.Star)});
            if(i<elements.Length&&elements[i]!=null){Grid.SetColumn(elements[i],i);g.Children.Add(elements[i]);}
        }
        return g;
    }
    static Grid Split(UIElement first,UIElement last){return Col(new double[]{1,0},first,last);}
    static DockPanel Frame(UIElement top,UIElement center,UIElement bottom=null){
        var p=new DockPanel();
        if(top!=null){DockPanel.SetDock(top,Dock.Top);p.Children.Add(top);}
        if(bottom!=null){DockPanel.SetDock(bottom,Dock.Bottom);p.Children.Add(bottom);}
        p.Children.Add(center);return p;
    }
    static ScrollViewer Scroll(UIElement child){return new ScrollViewer{Content=child,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};}
    static ComboBox Combo(IEnumerable<string> names,int index=0){
        var c=new ComboBox{ItemsSource=names.ToArray(),SelectedIndex=index};
        c.PreviewMouseWheel+=(s,e)=>{if(!c.IsDropDownOpen)e.Handled=true;};
        return c;
    }
    static TextBox Input(string text,int limit=100){return new TextBox{Text=text,MaxLength=limit};}
    static StackPanel Field(string title,FrameworkElement el){return Stack(T(title,13,Soft),Gap(el,5));}
    static TextBlock Sub(string title){return Gap(T(title.ToUpperInvariant(),12,Soft,true),12,0,7);}
    static string Format(double value){return value.ToString("#,0.##",CultureInfo.GetCultureInfo("ru-RU"));}
    static bool Match(string text,string q){return text.Replace('ё','е').IndexOf(q.Trim().Replace('ё','е'),StringComparison.OrdinalIgnoreCase)>=0;}
    readonly Dictionary<string,BitmapSource> images=new Dictionary<string,BitmapSource>();
    BitmapSource Asset(string atlas,int i=0){
        string key=atlas+i;
        if(!images.ContainsKey(atlas)){
            using(var src=Assembly.GetExecutingAssembly().GetManifestResourceStream(atlas+".png")){
                var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.StreamSource=src;bitmap.CacheOption=BitmapCacheOption.OnLoad;
                if(atlas=="gear")bitmap.DecodePixelWidth=512;
                bitmap.EndInit();bitmap.Freeze();images[atlas]=bitmap;
            }
        }
        var image=images[atlas];
        if(atlas=="rehan")return image;
        if(!images.ContainsKey(key)){
            int size=image.PixelWidth/4;
            var crop=new CroppedBitmap(image,new Int32Rect(i%4*size+1,i/4*size+1,size-2,size-2));
            crop.Freeze();images[key]=crop;
        }
        return images[key];
    }
    static readonly Lazy<EquipmentIcons> Portraits=new Lazy<EquipmentIcons>(()=>new EquipmentIcons("portraits.zip"));
    BitmapSource Avatar(int i,int trait){
        return Portraits.Value.Get("heroes"+db.heroes[i][trait+2]);
    }
    BitmapSource HeroArt(int i){return i==0?Asset("rehan"):Asset("heroes",i-1);}
    Border Pic(BitmapSource image,double side,string stroke=Line){
        return new Border{Width=side,Height=side,CornerRadius=new CornerRadius(7),BorderThickness=new Thickness(1),BorderBrush=Paint(stroke),
            Background=new ImageBrush(image){Stretch=Stretch.UniformToFill},VerticalAlignment=VerticalAlignment.Center};
    }
    Window Popup(string title,double width,double height,Window owner=null){
        var r=SystemParameters.WorkArea;
        return new Window{Owner=owner??this,Title=title+"  ·  TorchBuild",Background=Paint(Bg),Foreground=Paint(Ink),
            FontFamily=FontFamily,FontSize=14,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=Math.Min(width,r.Width-24),Height=Math.Min(height,r.Height-24),
            MinWidth=Math.Min(width,Math.Min(800,r.Width-24)),MinHeight=Math.Min(440,height),UseLayoutRounding=true};
    }
    FrameworkElement Foot(Window w,Action save,string ok="Сохранить",UIElement left=null){
        var cancel=B("Отмена",()=>w.Close());cancel.IsCancel=true;
        return Gap(Split(left,Row(cancel,Gap(B(ok,save,true),0,0,0,9))),16);
    }
    void Tell(string s,Window owner=null){MessageBox.Show(owner??this,s,"TorchBuild",MessageBoxButton.OK,MessageBoxImage.Information);}
    bool Confirm(string s,Window owner=null){return MessageBox.Show(owner??this,s,"TorchBuild",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;}
    FrameworkElement Numbers(Stats draft,bool all=false){
        var grid=new UniformGrid{Columns=3};
        foreach(var pair in Rules.Names.Where(p=>!new[]{"hit","dps","rate"}.Contains(p.Key)&&(all||p.Key!="aps"))){
            var k=pair.Key;var box=Input(Choice.Str(draft.V(k)),14);
            box.TextChanged+=(s,e)=>{
                double v;
                if(box.Text=="")v=0;
                else if(!double.TryParse(box.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out v)||!Rules.Real(v)||k=="aps"&&v<=0){
                    box.BorderBrush=Paint(Red);draft[k]=double.NaN;return;
                }
                box.BorderBrush=Paint(Line);draft[k]=k=="aps"&&v<=0?double.NaN:v;
            };
            grid.Children.Add(Gap(Field(pair.Value,box),6,10,5));
        }
        return grid;
    }
    void EditNumbers(Stats target,bool all,Window parent,Action finish){
        var w=Popup(all?"Базовые показатели":"Дополнительные бонусы",650,710,parent);
        var draft=new Stats(target);
        var content=Stack(T(all?"Базовые показатели":"Дополнительные бонусы",21,Ink,true),Gap(T(all?
            "Введите показатели без экипировки и уже учтённых бонусов. Скорость основного оружия заменяет базовую частоту атак.":
            "Здесь можно вручную учесть эффекты, которые не входят в автоматический расчёт.",13,Soft)),Gap(Numbers(draft,all)));
        w.Content=Gap(Frame(null,Scroll(content),Foot(w,()=>{
            if(!Rules.Mods(draft)){Tell("Проверьте выделенные значения.",w);return;}
            target.Clear();foreach(var kv in draft)if(kv.Value!=0)target[kv.Key]=kv.Value;
            w.Close();finish();
        })),20,20,20,20);w.ShowDialog();
    }

}
}
