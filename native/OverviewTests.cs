#if TEST
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckAdaptiveOverview(Catalog catalog,Planner plan){
        double width=plan.Width,height=plan.Height;
        var fixture=new Build{hero=0,name="Контроль компактного обзора"};
        try{
            plan.Width=870;plan.Height=690;
            plan.SelectBuild(fixture);plan.UpdateLayout();
            var dps=Find<Button>(plan).Single(button=>button.Tag as string=="dps-open-report");
            Assert(AutomationProperties.GetName(dps)=="Выбрать основной навык"&&
                Find<TextBlock>(dps).Any(text=>text.Text=="Выберите основной навык"),"empty compact DPS card points to skill selection");
            DialogAction(dialog=>{Assert(dialog.Title.StartsWith("Основной навык"),"empty DPS opens the primary skill picker");Press(dialog,"Отмена");});
            ClickTag(plan,"dps-open-report");
            fixture.skills[0]=new Skill{name="Ледяное кольцо"};
            fixture.damage=ScenarioTestProfile(100,2);fixture.damage.resistance[2]=0;
            plan.ShowMain();plan.UpdateLayout();
            var host=Find<ContentControl>(plan).Single(view=>view.Tag as string=="overview-layout");
            foreach(int narrow in new[]{870,900,950}){
                plan.Width=narrow;plan.UpdateLayout();
                var layout=(Grid)host.Content;
                var scroll=Find<ScrollViewer>(plan).First(viewer=>viewer.Content is Border);
                var portrait=Find<FrameworkElement>(layout).Single(view=>view.Tag as string=="overview-character");
                double portraitTop=portrait.TranslatePoint(new Point(),scroll).Y;
                Assert(layout.Tag as string=="overview-compact"&&layout.ColumnDefinitions.Count==2&&scroll.ScrollableWidth==0,
                    "compact overview uses two columns at "+narrow+" DIP");
                foreach(string tag in new[]{"dps-open-report","overview-survival","overview-pacts","skill-slot-0"}){
                    var button=Find<Button>(layout).Single(control=>control.Tag as string==tag);
                    var point=button.TranslatePoint(new Point(),scroll);
                    Assert(button.Focusable&&!string.IsNullOrEmpty(AutomationProperties.GetName(button))&&point.Y<portraitTop&&
                        point.Y+button.ActualHeight<=scroll.ActualHeight&&point.X+button.ActualWidth<=scroll.ActualWidth+1,
                        tag+" is named, focusable and visible before the portrait at "+narrow+" DIP · "+point+
                        " · portrait "+portraitTop+" · viewport "+scroll.ActualWidth+"×"+scroll.ActualHeight);
                }
            }
            plan.Width=1280;plan.UpdateLayout();
            Assert(((Grid)host.Content).Tag as string=="overview-wide"&&
                !Find<Button>(host).Any(button=>button.Tag as string=="overview-pacts")&&
                Find<Button>(host).Count(button=>(button.Tag as string??"").StartsWith("gear-slot-")&&
                    !string.IsNullOrEmpty(AutomationProperties.GetName(button)))==10,
                "resizing restores the wide overview and accessible gear slots");
            plan.Width=900;plan.UpdateLayout();
            Assert(((Grid)host.Content).Tag as string=="overview-compact","resizing back reuses the compact route");
        }finally{
            plan.Width=width;plan.Height=height;plan.ShowMain();
        }
        System.Console.WriteLine("OK D37: adaptive overview at 870/900/950 and 1280 DIP, primary actions and accessible names");
    }
}
}
#endif
