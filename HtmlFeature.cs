using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Only the temporary worker loads the HTML layout and scripting engines. Its
// output consists of a small bitmap. Action buttons are always host controls.
internal static class HtmlFeature
{
    record Request(string Markup,string Language,string Version,string Accent);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int Paint(int kind,[MarshalAs(UnmanagedType.LPUTF8Str)] string text,int size,int bold,int x,int y,int width,int height,uint color);
    [DllImport("FeaturePage.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int Layout([MarshalAs(UnmanagedType.LPUTF8Str)]string html,
        [MarshalAs(UnmanagedType.LPUTF8Str)]string js,Paint callback);
    public static async Task<FeaturePage> Parse(byte[] data,Version version,CancellationToken token)
    {
        string html=new UTF8Encoding(false,true).GetString(data).TrimStart('\uFEFF');
        if(html.Contains('\0'))throw new InvalidDataException();
        var request=new Request(html,L.Current,version.ToString(),"#"+(Theme.Accent.ToArgb()&0xffffff).ToString("X6"));
        var config=new ProcessStartInfo(Environment.ProcessPath,"--banner-worker")
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.ASCII,
            WorkingDirectory=AppContext.BaseDirectory
        };
        using var worker=Process.Start(config);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(5000);
        using var reg=timeout.Token.Register(()=>{try{worker.Kill(true);}catch{}});
        var result=worker.StandardOutput.ReadToEndAsync(timeout.Token);
        await worker.StandardInput.WriteAsync(JsonSerializer.Serialize(request)).ConfigureAwait(false);
        worker.StandardInput.Close();
        await worker.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        string png=await result.ConfigureAwait(false);
        if(worker.ExitCode!=0||png.Length==0||png.Length>300000)throw new InvalidDataException();
        var tags=Buttons.Matches(html);
        string install="Download and install",other="Release notes";
        FeatureAction action=FeatureAction.Details;
        foreach(Match tag in tags)
        {
            string label=System.Net.WebUtility.HtmlDecode(tag.Groups[2].Value.Trim());
            if(label.Length==0 || label.Length>40 || label.Any(char.IsControl))continue;
            switch(tag.Groups[1].Value.ToLowerInvariant()){
                case "install":install=label;break;
                case "details":other=label;action=FeatureAction.Details;break;
                case "dismiss":other=label;action=FeatureAction.Dismiss;break;
            }
        }
        return new FeaturePage("ScreenRec "+version,"",install,other,action,Convert.FromBase64String(png));
    }
    static readonly Regex Buttons=new("""<screenrec-button\s+action=['"](install|details|dismiss)['"]\s*>([^<>]{1,80})</screenrec-button>""",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    public static int Worker()
    {
        try
        {
            using var input=new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false,true));
            var request=JsonSerializer.Deserialize<Request>(input.ReadToEnd());
            if(request==null||request.Markup.Length>32768)return 2;
            var api=JsonSerializer.Serialize(new {language=request.Language,version=request.Version,accent=request.Accent});
            var js=new StringBuilder("let __output='';const ScreenRec=Object.freeze({..."+api+",render:(s)=>{__output=String(s)}});\n");
            string html=Regex.Replace(request.Markup,"<script\\s*>([\\s\\S]*?)</script\\s*>",m=>{
                js.AppendLine(m.Groups[1].Value);return "";
            },RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(100));
            html=Buttons.Replace(html,"");
            js.AppendLine(";__output;");
            using var canvas=new Bitmap(480,88,PixelFormat.Format32bppPArgb);
            using var g=Graphics.FromImage(canvas);
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var fmt=(StringFormat)StringFormat.GenericTypographic.Clone();
            fmt.FormatFlags|=StringFormatFlags.MeasureTrailingSpaces|StringFormatFlags.NoWrap;
            var fonts=new Dictionary<(int,int),Font>();
            bool drawn=false,failed=false;
            int Render(int kind,string text,int px,int bold,int x,int y,int w,int h,uint argb)
            {
                try{
                    if(kind==2){
                        using var fill=new SolidBrush(Color.FromArgb((int)argb));
                        g.FillRectangle(fill,x,y,w,h);return 0;
                    }
                    if(!fonts.TryGetValue((px,bold),out var font))
                        fonts[(px,bold)]=font=new Font("Segoe UI",Math.Clamp(px,9,32),bold==1?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
                    if(kind==0)return (int)Math.Ceiling(g.MeasureString(text,font,4096,fmt).Width);
                    using var b=new SolidBrush(Color.FromArgb((int)argb));
                    g.DrawString(text,font,b,x,y,fmt);
                    drawn|=!string.IsNullOrWhiteSpace(text)&&y<88&&x<480;
                }catch{failed=true;}
                return 0;
            }
            try{if(Layout(html,js.ToString(),Render)==0||failed||!drawn)return 3;}
            finally{foreach(var f in fonts.Values)f.Dispose();}
            using var bytes=new MemoryStream();
            canvas.Save(bytes,ImageFormat.Png);
            using var output=Console.OpenStandardOutput();
            output.Write(Encoding.ASCII.GetBytes(Convert.ToBase64String(bytes.ToArray())));
            return 0;
        }
        catch{return 4;}
    }
}
