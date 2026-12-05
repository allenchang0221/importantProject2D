import sys
# usage: s2s.py ch qi x0 y0 x1 y1 [x0 y0 x1 y1 ...] -> source rects; also writes preview /tmp/o.png
from PIL import Image
ch=sys.argv[1]; qi=int(sys.argv[2]); v=list(map(int,sys.argv[3:]))
rows=[l.split('\t') for l in open(f'ch{ch}/index.tsv').read().split('\n') if l]
SH=1500;y=0;sn=0;pos={}
for r in rows:
    w,h=map(int,r[3].split('x')); sc=min(1.0,1180/w); dh=int(h*sc)+40
    if y+dh>SH: y=0
    pos[int(r[1])]=(y+34,sc,r[2]); y+=dh+6
oy,sc,name=pos[qi]
im=Image.open(f'/home/claude/src/{name}.png').convert('RGBA');bg=Image.new('RGBA',im.size,'white');im=Image.alpha_composite(bg,im).convert('RGB')
out=[];crops=[]
for i in range(0,len(v),4):
    x0,y0,x1,y1=v[i:i+4]
    r=[round((x0-10)/sc),round((y0-oy)/sc),round((x1-x0)/sc),round((y1-y0)/sc)]
    out.append(r); crops.append(im.crop((r[0],r[1],r[0]+r[2],r[1]+r[3])))
W=sum(c.width for c in crops)+10*len(crops);H=max(c.height for c in crops)
p=Image.new('RGB',(W,H),'gray');x=0
for c in crops: p.paste(c,(x,0)); x+=c.width+10
p.save('/tmp/o.png'); print(name,out)
