using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace InterviewCorgi
{
    public sealed class ShortcutEditor : Grid
    {
        readonly int[] slots=new int[3];
        readonly TextBox[] boxes=new TextBox[3];
        readonly List<int> recorded=new List<int>();
        readonly HashSet<int> recordingDown=new HashSet<int>();
        readonly Action<int[]> save;
        readonly Action<bool> suspend;
        readonly TextBlock feedback;
        readonly Button record;
        bool recording;
        public ShortcutEditor(string label,int[] keys,Action<int[]> save,Action<bool> suspend)
        {
            this.save=save;this.suspend=suspend;Margin=new Thickness(0,3,0,8);
            ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(130)});
            for(int i=0;i<3;i++)ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(65)});ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(58)});ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(60)});
            RowDefinitions.Add(new RowDefinition());RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var caption=Ui.Text(label,12);caption.VerticalAlignment=VerticalAlignment.Center;Children.Add(caption);
            for(int i=0;i<3;i++){
                int slot=i;var box=Ui.Input("");box.IsReadOnly=true;box.TextAlignment=TextAlignment.Center;box.Padding=new Thickness(3,8,3,8);box.Margin=new Thickness(3);box.MinWidth=0;
                box.ToolTip="点击后按一个键；三个格子组成同时按下的组合。Esc 取消，右侧清空可移除组合。";
                box.PreviewMouseDown+=(s,e)=>{if(recording||e.ChangedButton==MouseButton.Left)return;e.Handled=true;var candidate=(int[])slots.Clone();candidate[slot]=ShortcutKeys.MouseCode(e.ChangedButton);Commit(candidate);};
                box.PreviewMouseWheel+=(s,e)=>{if(recording||!box.IsKeyboardFocused)return;e.Handled=true;var candidate=(int[])slots.Clone();candidate[slot]=e.Delta>0?ShortcutKeys.WheelUp:ShortcutKeys.WheelDown;Commit(candidate);};
                box.PreviewKeyDown+=(s,e)=>{
                    var key=e.Key==Key.System?e.SystemKey:e.Key;if(key==Key.Tab)return;e.Handled=true;if(e.IsRepeat||key==Key.Escape)return;
                    int vk=ShortcutKeys.Normalize(KeyInterop.VirtualKeyFromKey(key));if(vk<8)return;
                    var candidate=(int[])slots.Clone();candidate[slot]=vk;
                    if(candidate.Where(k=>k!=0).Distinct().Count()!=candidate.Count(k=>k!=0)){feedback.Text="同一个键只需填一次。";return;}Commit(candidate);
                };
                boxes[i]=box;Grid.SetColumn(box,i+1);Children.Add(box);
            }
            record=Ui.Button("录制",()=>{recording=true;recorded.Clear();recordingDown.Clear();record.Content="请按键";feedback.Text="按 1～3 个键或在此行操作鼠标，松开保存；Esc 取消。";record.Focus();});
            record.Padding=new Thickness(6);record.Margin=new Thickness(5,3,3,3);Grid.SetColumn(record,4);Children.Add(record);
            record.PreviewKeyDown+=(s,e)=>{
                if(!recording)return;var key=e.Key==Key.System?e.SystemKey:e.Key;e.Handled=true;
                if(key==Key.Escape){EndRecording();feedback.Text="已取消录制";return;}
                int vk=ShortcutKeys.Normalize(KeyInterop.VirtualKeyFromKey(key));if(vk<8||e.IsRepeat)return;
                RecordDown(vk);
            };
            record.PreviewKeyUp+=(s,e)=>{if(!recording)return;e.Handled=true;RecordUp(ShortcutKeys.Normalize(KeyInterop.VirtualKeyFromKey(e.Key==Key.System?e.SystemKey:e.Key)));};
            PreviewMouseDown+=(s,e)=>{if(!recording)return;e.Handled=true;RecordDown(ShortcutKeys.MouseCode(e.ChangedButton));};
            PreviewMouseUp+=(s,e)=>{if(!recording)return;e.Handled=true;RecordUp(ShortcutKeys.MouseCode(e.ChangedButton));};
            PreviewMouseWheel+=(s,e)=>{if(!recording)return;e.Handled=true;int key=e.Delta>0?ShortcutKeys.WheelUp:ShortcutKeys.WheelDown;RecordDown(key);RecordUp(key);};
            var clear=Ui.Button("清空",()=>{EndRecording();Commit(new int[0]);});clear.Padding=new Thickness(5);clear.Margin=new Thickness(3);Grid.SetColumn(clear,5);Children.Add(clear);
            var mouse=Ui.Button("鼠标",()=>{});mouse.Padding=new Thickness(4);mouse.Margin=new Thickness(3);var menu=new ContextMenu();mouse.ContextMenu=menu;
            foreach(int key in ShortcutKeys.MouseKeys){int selected=key;var item=new MenuItem{Header=ShortcutKeys.Name(key)};item.Click+=(s,e)=>{EndRecording();var candidate=(int[])slots.Clone();int slot=Array.FindIndex(candidate,k=>ShortcutKeys.IsMouse(k));if(slot<0)slot=Array.FindIndex(candidate,k=>k==0);if(slot<0){feedback.Text="三个格子已填满，请先清空组合。";return;}candidate[slot]=selected;Commit(candidate);};menu.Items.Add(item);}
            mouse.Click+=(s,e)=>{mouse.Focus();menu.PlacementTarget=mouse;menu.IsOpen=true;};Grid.SetColumn(mouse,6);Children.Add(mouse);
            feedback=Ui.Text("",11,"#64748B");feedback.Margin=new Thickness(0);Grid.SetRow(feedback,1);Grid.SetColumn(feedback,1);Grid.SetColumnSpan(feedback,6);Children.Add(feedback);
            LoadKeys(keys);
            IsKeyboardFocusWithinChanged+=(s,e)=>{suspend(IsKeyboardFocusWithin);if(!IsKeyboardFocusWithin)EndRecording();};
            Unloaded+=(s,e)=>{EndRecording();if(IsKeyboardFocusWithin)suspend(false);};
        }
        void LoadKeys(int[] keys){Array.Clear(slots,0,slots.Length);if(keys!=null)Array.Copy(keys,slots,Math.Min(3,keys.Length));for(int i=0;i<3;i++)boxes[i].Text=ShortcutKeys.Name(slots[i]);}
        void RecordDown(int key){if(key==0)return;recordingDown.Add(key);if(!recorded.Contains(key))recorded.Add(key);if(recorded.Count>3){EndRecording();feedback.Text="最多三个键，原设置未改变。";return;}feedback.Text=ShortcutKeys.Label(recorded.ToArray());}
        void RecordUp(int key){if(!recording)return;recordingDown.Remove(key);if(recordingDown.Count==0){var candidate=recorded.ToArray();EndRecording();Commit(candidate);}}
        void Commit(int[] keys){try{var filled=keys.Where(k=>k!=0).ToArray();if(filled.Distinct().Count()!=filled.Length)throw new InvalidOperationException("同一个键只需填一次。");save(keys);LoadKeys(keys);feedback.Text=keys.Length==0?"已清空":"已保存："+ShortcutKeys.Label(keys);}catch(Exception ex){feedback.Text=ex.Message;}}
        void EndRecording(){recording=false;record.Content="录制";recordingDown.Clear();}
    }
}
