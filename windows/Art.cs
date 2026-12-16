using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using CodexWeek;
class Art {
    static void Main(){
        int[] sizes={16,20,24,32,40,48,64,128,256};
        using(var file=new BinaryWriter(File.Create("CodexWeek.ico"))){
            file.Write((short)0);file.Write((short)1);file.Write((short)sizes.Length);
            int start=6+sizes.Length*16;
            foreach(int size in sizes){
                using(var b=Paint.Logo(size))
                using(var encoded=new MemoryStream()){
                    b.Save(encoded,ImageFormat.Png);
                    file.Write((byte)size);file.Write((byte)size);file.Write((short)0);file.Write((short)1);file.Write((short)32);
                    file.Write((int)encoded.Length);file.Write(start);
                    long pos=file.BaseStream.Position;file.BaseStream.Position=start;
                    file.Write(encoded.ToArray());start+=(int)encoded.Length;
                    file.BaseStream.Position=pos;
                }
            }
        }
    }
}
