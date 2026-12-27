"""Test native renderer directly. Pass the path to FeaturePage.dll or libFeaturePage.so."""
import ctypes as c, sys, re, time
lib = c.CDLL(sys.argv[1])
T=c.CFUNCTYPE(c.c_int,c.c_int,c.c_char_p,*([c.c_int]*6),c.c_uint)
lib.Layout.argtypes=[c.c_char_p,c.c_char_p,T]
words=[]
@T
def paint(kind,text,px,bold,x,y,w,h,argb):
    if kind==1:words.append((text.decode(),x,y,px,argb))
    return len(text.decode())*7 if kind==0 else 0
assert lib.Layout(b'<body><p style="font-size:18px;color:#204060">Media</p></body>',b'',paint)==1
assert any(w[0]=='Media' and w[3:]==(18,0xff204060) for w in words),words
print('PASS HTML and CSS')
words.clear()
doc=open('docs/page.example.html',encoding='utf-8').read()
js="let __output='';const ScreenRec=Object.freeze({language:'vi',version:'4.0.0',render:s=>{__output=String(s)}});"+re.search(r'<script>([\s\S]+?)</script>',doc)[1]+";__output;"
assert lib.Layout(b'',js.encode(),paint)==1
assert "4.0.0" in ''.join(w[0] for w in words) and any("Khám" in w[0] for w in words),words
print('PASS localized template')
assert lib.Layout(b'',b'new Array(999999999).fill(1)',paint)==0
assert lib.Layout(b'',b'fetch("test")',paint)==0
start=time.monotonic()
assert lib.Layout(b'',b'while(true){}',paint)==0
assert time.monotonic()-start<1
print('PASS memory, no fetch, script timeout')
