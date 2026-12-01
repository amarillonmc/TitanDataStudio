using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace TitanDataStudio
{
    internal static class VerifyMmd
    {
        static void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidDataException(description);
        }

        static void Text(BinaryWriter w, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            w.Write(bytes.Length);
            w.Write(bytes);
        }

        static void Floats(BinaryWriter w, params float[] values)
        {
            foreach (var value in values) w.Write(value);
        }

        // One textured triangle, UTF-8 strings, one-byte indices and a BDEF1 root.
        // Keeping this fixture independent of the importer also exercises its byte layout.
        static void WriteFixture(string path, byte lastIndex, string texture, byte materialFlags = 0)
        {
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(Encoding.ASCII.GetBytes("PMX "));
                w.Write(2f);
                w.Write(new byte[] { 8, 1, 0, 1, 1, 1, 1, 1, 1 });
                Text(w, "三角"); Text(w, "Triangle"); Text(w, ""); Text(w, "");
                w.Write(3);
                foreach (var point in new [] { new float[] { 0,0,0 }, new float[] { 0,2,0 }, new float[] { 1,0,0 } })
                {
                    Floats(w, point); Floats(w, 0,0,-1); Floats(w, point[0],1-point[1]/2);
                    w.Write((byte)0); w.Write((byte)0); w.Write(1f);
                }
                w.Write(3); w.Write((byte)0); w.Write((byte)1); w.Write(lastIndex);
                w.Write(1); Text(w, texture);
                w.Write(1); Text(w, "面"); Text(w, "Surface");
                Floats(w, 1,1,1,1, 0,0,0, 0, 1,1,1);
                w.Write(materialFlags); Floats(w, 0,0,0,1, 0);
                w.Write((byte)0); w.Write((sbyte)-1); w.Write((byte)0);
                w.Write((byte)1); w.Write((byte)0); Text(w, ""); w.Write(3);
                w.Write(1); Text(w, "センター"); Text(w, "root"); Floats(w, 0,0,0);
                w.Write((sbyte)-1); w.Write(0); w.Write((ushort)0); Floats(w, 0,1,0);
                w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            }
        }

        internal static void Run(string client, string scratch, string character)
        {
            string source = Directory.CreateDirectory(Path.Combine(scratch,"pmx-input")).FullName;
            string output = Directory.CreateDirectory(Path.Combine(scratch,"pmx-output")).FullName;
            string pmx = Path.Combine(source,"triangle.pmx"), png = Path.Combine(source,"三角.png");
            using (var image = new Bitmap(4,4))
            {
                image.SetPixel(0,0,Color.Red);
                image.SetPixel(0,3,Color.FromArgb(128,0,255,0));
                image.Save(png,ImageFormat.Png);
            }
            WriteFixture(pmx,2,Path.GetFileName(png));
            var plan = MmdExport.Prepare(pmx,output,"Tri",MmdPurpose.Item,30,client);
            Check(!Directory.EnumerateFiles(output).Any(),"Preparing the PMX export wrote files.");
            plan.Write();
            string modelPath = Path.Combine(output,"Tri.bmd");
            var scene = new AssetScene(modelPath,client);
            Check(scene.Missing.Count == 0 && scene.Model.Meshes.Sum(m=>m.Faces.Count) == 1,"Triangle or texture missing after conversion.");
            Check(scene.Model.Version == 10 && scene.Model.Pose(0,0).Length > 0,"Unreadable item pose.");
            Check(MmdExport.Prepare(pmx,output,"Tri",MmdPurpose.Item,30,client).Changes.Count == 0,"Identical export created changes.");
            string packed = AssetImages.TexturePath(output,scene.Model.Meshes.First().Texture,client);
            using (var bitmap = AssetImages.Read(packed))
            {
                Check(bitmap.GetPixel(0,0).ToArgb() == Color.Red.ToArgb() && bitmap.GetPixel(0,3).A == 128,
                    "Texture orientation, color or alpha changed.");
            }

            WriteFixture(pmx,3,Path.GetFileName(png));
            ExpectFailure(()=>MmdExport.Prepare(pmx,output,"BadFace",MmdPurpose.Item,30,client));
            WriteFixture(pmx,2,"absent.png");
            ExpectFailure(()=>MmdExport.Prepare(pmx,output,"MissingTexture",MmdPurpose.Item,30,client));
            File.WriteAllBytes(pmx,new byte[]{80,77,88,32});
            ExpectFailure(()=>MmdExport.Prepare(pmx,output,"Truncated",MmdPurpose.Item,30,client));
            Check(Directory.GetFiles(output).Length == 2,"A failed conversion changed the output folder.");
            WriteFixture(pmx,2,Path.GetFileName(png),1);
            MmdExport.Prepare(pmx,output,"Double",MmdPurpose.Item,30,client).Write();
            var twoSided = AssetModel.Load(Path.Combine(output,"Double.bmd"));
            var normals = twoSided.Meshes.SelectMany(mesh=>mesh.Faces.Select(face=>mesh.Normals[face.NormalA])).ToArray();
            Check(normals.Length == 2 && Vector3.Dot(normals[0],normals[1]) < -0.99f,"Missing or incorrectly lit PMX back face.");
            Console.WriteLine("PMX item round trip, texture alpha, missing texture, invalid face and truncation passed.");
            if (String.IsNullOrEmpty(character)) return;

            int totalFaces = 0;
            foreach (var purpose in new[]{MmdPurpose.Npc,MmdPurpose.Item,MmdPurpose.Equipment})
            {
                string dir = Directory.CreateDirectory(Path.Combine(scratch,"character-"+purpose)).FullName;
                bool equipment = purpose == MmdPurpose.Equipment;
                var sample = MmdExport.Prepare(character,dir,equipment?"Male123":"Character",purpose,equipment?180:140,client);
                sample.Write();
                var models = Directory.GetFiles(dir,"*.bmd");
                Check(models.Length == (equipment?5:1),"Incorrect BMD count for "+purpose);
                int faces = 0;
                foreach (string file in models)
                {
                    var result = new AssetScene(file,client);
                    Check(result.Missing.Count == 0 && result.Model.Meshes.Any(m=>m.Faces.Count>0),"Empty or untextured "+file);
                    faces += result.Model.Meshes.Sum(m=>m.Faces.Count);
                    for(int i=0;i<result.Model.Frames.Length;i++)
                        result.Model.Pose(i,result.Model.Frames[i]-1);
                }
                if (totalFaces == 0) totalFaces = faces;
                Check(faces == totalFaces,"The exported parts lost or duplicated character triangles.");
                Console.WriteLine("Converted and reopened {0} as {1} ({2} models).",Path.GetFileName(character),purpose,models.Length);
            }
        }

        static void ExpectFailure(Action operation)
        {
            try { operation(); }
            catch (InvalidDataException) { return; }
            catch (IOException) { return; }
            throw new Exception("Invalid PMX input was accepted.");
        }
    }
}
