using System.Windows;
using System.Windows.Controls;

sealed partial class UiScenarios
{
    int Slots() => Buttons(Value<ContentControl>("inspector")).Count(b => Name(b).StartsWith("标注样式 "));

    async Task CheckAnnotationToolsAsync()
    {
        Run("AddMark","arrow");
        CheckThat(Slots()==0, "Empty annotation tool has no slots");
        CheckThat(Project().Annotations.Length==0,"choosing a brush does not insert");
        Run("BeginCanvas",new Point(.78,.32), false);
        Run("DragCanvas",new Point(.46,.54));
        CheckThat(Project().Annotations.Length==0,"drag remains a preview");
        Run("EndCanvas",new Point(.46,.54));
        CheckThat(Project().Annotations is [{ReverseX:true,ReverseY:true,Size:2,Animate:true}],"arrow inserted with both axes reversed");
        await Task.Delay(800);
        CheckThat(Slots()==4, "Four annotation styles on selected arrow");
        await Save("Annotation");
        Run("Travel",false);
        Run("AddMark","rect");
        Run("BeginCanvas",new Point(.2,.25),false);
        Run("DragCanvas",new Point(.6,.5));
        Run("CancelCanvas");
        CheckThat(Project().Annotations.Length==0,"escape discards brush draft");
        Run("AddMark","dashed");
        Run("BeginCanvas",new Point(.2,.25),false);
        Run("EndCanvas",new Point(.6,.5));
        CheckThat(Project().Annotations is [{ Rounded:false, Glow:.2f, Shadow:.5f, Size:2 }],"straight box defaults");
        Toggle("圆角");
        CheckThat(Project().Annotations is [{Rounded:true}],"opt in to rounded corners");
        Run("Travel",false);
        Run("Travel",false);
        double lightTime = Value<double>("time");
        Run("AddMark","spotlight");
        CheckThat(Project().Annotations is [{Spot.Follow:true} light] && light.Start==lightTime && Value<string?>("drawTool")==null,
            "spotlight inserts on the playhead without canvas input");
        CheckThat(Slots()==0,"No color presets on spotlight");
        await Save("Spotlight");
        Toggle("跟随光标");
        CheckThat(Project().Annotations is [{Spot.Follow:false}],"pin light");
        Run("Travel",false);
        Run("Travel",false);
        CheckThat(Project().Annotations.Length==0,"one undo removes the inserted spotlight");
        Run("AddMark","text");
        Run("BeginCanvas",new Point(.48,.37),false);
        Run("EndCanvas",new Point(.48,.37));
        CheckThat(Project().Annotations is [{Kind:"text",Size:56,Animate:true}],"text keeps its own font size");
        Run("Travel",false);
        Run("AddCaption");
        CheckThat(Project().Captions.Length==5,"caption inserted");
        Run("Travel",false);
        int originalZooms = Project().Zooms.Length;
        Run("AddZoom");
        CheckThat(Project().Zooms.Length==originalZooms+1,"zoom inserted");
        Run("Travel",false);
    }
}
