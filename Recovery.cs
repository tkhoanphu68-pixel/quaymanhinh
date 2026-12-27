using System.Buffers.Binary;
// Read complete ISO BMFF boxes only. Never edit the damaged original.
static class Recovery
{
    internal static long CompleteLength(Stream source)
    {
        long end=0;bool init=false,moof=false;
        Span<byte> h=stackalloc byte[16];
        source.Position=0;
        while(source.Length-source.Position>=8)
        {
            long start=source.Position;
            source.ReadExactly(h[..8]);long n=BinaryPrimitives.ReadUInt32BigEndian(h);
            if(n==1)
            {
                if(source.Length-source.Position<8)break;
                source.ReadExactly(h[8..]);n=BinaryPrimitives.ReadInt64BigEndian(h[8..]);
                if(n<16)break;
            }
            if(n<8 || n>source.Length-start)break;
            var type=h[4..8];
            if(type.SequenceEqual("moov"u8))init=true;
            if(type.SequenceEqual("moof"u8))moof=init;
            if(type.SequenceEqual("mdat"u8)&&moof){end=start+n;moof=false;}
            source.Position=start+n;
        }
        return end;
    }
    public static void Copy(string path)
    {
        using var file=File.OpenRead(path); long remaining=CompleteLength(file);
        if(remaining==0)throw new InvalidDataException(L.T("No complete MP4 fragment."));
        file.Position=0;
        var dest=Path.ChangeExtension(path,"recovered.mp4");
        using var copy=new FileStream(dest,FileMode.CreateNew,FileAccess.Write);
        byte[] buf=new byte[65536];
        while(remaining>0){int count=(int)Math.Min(buf.Length,remaining);file.ReadExactly(buf.AsSpan(0,count));copy.Write(buf,0,count);remaining-=count;}
    }
}

