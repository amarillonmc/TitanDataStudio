using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace TitanDataStudio
{
    internal static partial class VerifyUI
    {
        static void MapMouse(Control control,string method,Point p)
        {
            typeof(Control).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)
                .Invoke(control,new object[]{new MouseEventArgs(MouseButtons.Left,1,p.X,p.Y,0)});
            Application.DoEvents();
        }

        static void CaptureMap(MapEditor window,string file,MapViewport viewport=null)
        {
            var size=window.ClientSize;
            using(var image=new Bitmap(window.Width,window.Height))
            {
                window.DrawToBitmap(image,new Rectangle(Point.Empty,window.Size));
                Point corner=window.PointToScreen(Point.Empty);
                using(var client=image.Clone(new Rectangle(corner.X-window.Left,corner.Y-window.Top,size.Width,size.Height),PixelFormat.Format32bppArgb))
                {
                    if(viewport!=null)
                    {
                        using(var frame=viewport.CaptureFrame())
                        using(var g=Graphics.FromImage(client))
                        {
                            Check(frame!=null,"GL capture: "+viewport.Error);
                            g.DrawImageUnscaled(frame,window.PointToClient(viewport.PointToScreen(Point.Empty)));
                        }
                    }
                    client.Save(Path.Combine(Path.GetDirectoryName(ini),file+".png"),ImageFormat.Png);
                }
            }
        }

        static void ExerciseMap(string root,string serverRoot,string scratch,Studio studio)
        {
            stage="opening the world editor";
            Check(Button(studio,"地图编辑器…").Visible,"Map editor button missing");
            var cfg=new Settings(Path.Combine(scratch,"map.ini"));
            cfg.Set("ClientRoot",root);cfg.Set("ServerRoot",serverRoot);
            using(var editor=new MapEditor(cfg))
            {
                editor.Show();Application.DoEvents();
                var canvas=Named<MapCanvas>(editor,"mapCanvas");
                var viewport=Named<MapViewport>(editor,"mapViewport");
                Check(canvas.Map!=null && canvas.Map.Id==124,"Default map did not load");
                CaptureMap(editor,"map-plan");
                stage="rendering terrain and models";
                editor.SetView(true);Application.DoEvents();
                var p=new Point(viewport.Width/2,viewport.Height/2);
                PointF cell;
                Check(viewport.Error==null && viewport.Pick(p,out cell),"3D picking: "+viewport.Error);
                CaptureMap(editor,"map-scene",viewport);
                stage="3D editing";
                editor.Choose(MapTool.Raise);
                var original=canvas.Map.Height.ToArray();
                MapMouse(viewport,"OnMouseDown",p);MapMouse(viewport,"OnMouseUp",p);
                Check(!original.SequenceEqual(canvas.Map.Height),"3D brush ignored");
                editor.Step(true);
                Check(original.SequenceEqual(canvas.Map.Height),"Height undo failed");
                editor.SetView(false);editor.Choose(MapTool.Wall);Application.DoEvents();
                stage="drawing an ATT stroke";
                p=new Point(canvas.Width/2,canvas.Height/2);
                canvas.Pick(p,out cell);
                int i=(int)cell.X+256*(int)cell.Y;
                var attr=canvas.Map.Attr.ToArray();
                MapMouse(canvas,"OnMouseDown",p);p.Offset((int)(canvas.CellSize*12),0);
                MapMouse(canvas,"OnMouseMove",p);MapMouse(canvas,"OnMouseUp",p);
                Check((canvas.Map.Attr[i]&8)!=0 && (canvas.Map.Attr[i+10]&8)!=0,"Stroke missed a cell");
                editor.Step(true);Check(attr.SequenceEqual(canvas.Map.Attr),"Undo did not restore full stroke");
                editor.Step(false);Check((canvas.Map.Attr[i+10]&8)!=0,"Redo failed");
                editor.Step(true);
                stage="placing a scene model";
                editor.Choose(MapTool.Object);
                int count=canvas.Map.Objects.Count;
                MapMouse(canvas,"OnMouseDown",p);MapMouse(canvas,"OnMouseUp",p);
                Check(canvas.Map.Objects.Count==count+1,"Could not place object");
                editor.Step(true);
                editor.Choose(MapTool.Tile);
                CaptureMap(editor,"map-tiles");
                editor.Choose(MapTool.Select);
                stage="creating a standalone world";
                var toolbar=Find<ToolStrip>(editor).Single(t=>t.Items["mapNew"]!=null);
                using(var timer=new Timer{Interval=55})
                {
                    timer.Tick+=(s,e)=>{
                        var d=Application.OpenForms.OfType<MapDialog>().FirstOrDefault();
                        if(d==null)return;
                        timer.Stop(); ((Button)d.AcceptButton).PerformClick();
                    };
                    timer.Start();
                    toolbar.Items["mapNew"].PerformClick();
                }
                Check(canvas.Map.IsNew && canvas.Map.Objects.Count==0 && canvas.Map.Gates.Count==1,"New world failed");
                MapCommands.Validate(cfg,canvas.Map);
                editor.Bind(canvas.Map,null,true);
                toolbar.Items["mapExample"].PerformClick();
                Application.DoEvents();
                Check(viewport.Visible && canvas.Map.NameEng=="Windbell Isle" && canvas.Map.Objects.Count>800,"Bundled example missing");
                string project=Path.Combine(scratch,"example.txt");
                if(File.Exists(project))
                {
                    string path=File.ReadAllText(project);
                    editor.Bind(MapStorage.Open(path),path,true);Application.DoEvents();
                }
                editor.SetView(false);Application.DoEvents();
                CaptureMap(editor,"map-example");
                editor.SetView(true);Application.DoEvents();
                CaptureMap(editor,"map-example-scene",viewport);
                editor.Bind(canvas.Map,null,true);
                editor.Close();
            }
            Console.WriteLine("Map editor loaded 124, rendered 2D and 3D, edited height, painted ATT, undid/redid, placed a model and created a new world.");
        }
    }
}
