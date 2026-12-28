# 紙を写した表から、数字の並びを切り出す。出す物：半ページごとの、行、欄、文字の画像
import sys,os,glob,pickle,numpy as np
from PIL import Image
from scipy import ndimage as nd
def 文字(a,x0):
    l,n=nd.label(a,np.ones((3,3))); o=nd.find_objects(l); r=[]
    for i,s in enumerate(o):
        h=s[0].stop-s[0].start; w=s[1].stop-s[1].start
        if 5<=h<=34 and 2<=w<=60: r.append((s[1].start,s[0].start,s[1].stop,s[0].stop,i+1))
    return l,r
def 傾き(点):
    x,y=点[:,0],点[:,1]; best=(0,0)
    for s in np.arange(-0.02,0.0201,0.0005):
        q=np.bincount(np.round(y-s*x-(y-s*x).min()).astype(int)); q=np.convolve(q,[1,1,1]); v=(q.astype(float)**2).sum()
        if v>best[0]: best=(v,s)
    return best[1]
_本=sys.argv[1] if len(sys.argv)>1 else ''
字幅=13.0 if '0079170' in _本 else 13.4 if '00791489' in _本 else 15.8 if '00791462' in _本 else 12.4
def 三角(a,c):
    b=a[c[1]:c[3],c[0]:c[2]]; h,w=b.shape
    if not 1.25*字幅<w<2.1*字幅: return False
    def 幅(r): x=np.where(r.any(0))[0]; return (x[-1]-x[0]+1)/w if len(x) else 0
    return 幅(b[:max(2,h//5)])<0.45 and 幅(b[-max(2,h//5):])>0.8 and b[h//3:int(h*0.75),int(w*0.42):int(w*0.58)].mean()<0.35
def 半分(a,名):
    H,W=a.shape
    l,cs=文字(a,0)
    big=[c for c in cs if 15<=c[3]-c[1]<=27 and 4<=c[2]-c[0]<=22]
    if len(big)<60: return None
    pts=np.array([((c[0]+c[2])/2,c[3]) for c in big]); s=傾き(pts)
    # 傾きを直した座標
    def yy(c): return (c[1]+c[3])/2-s*(c[0]+c[2])/2
    def xr(c): return c[2]+s*(c[1]+c[3])/2
    big.sort(key=yy); rows=[]; cur=[big[0]]
    for c in big[1:]:
        if yy(c)-np.mean([yy(d) for d in cur[-6:]])>9: rows.append(cur); cur=[c]
        else: cur.append(c)
    rows.append(cur)
    out=[]
    for r in rows:
        ym=np.median([yy(c) for c in r]);
        # 欠けた小さい部品もつなぐ
        hh=np.median([c[3]-c[1] for c in r]); near=[c for c in cs if abs(yy(c)-ym)<=(hh*0.36 if c[3]-c[1]>=hh-2 else (hh-(c[3]-c[1]))/2+2.5) and (c[3]-c[1]>=7 or c[2]-c[0]>=7)]
        near.sort(key=lambda c:c[0]); m=[]
        for c in near:
            if m and min(c[2],m[-1][2])-max(c[0],m[-1][0])>0.4*min(c[2]-c[0],m[-1][2]-m[-1][0]): p=m[-1]; m[-1]=(min(p[0],c[0]),min(p[1],c[1]),max(p[2],c[2]),max(p[3],c[3]))
            else: m.append(c[:4])
        m=[c for c in m if hh-4<=c[3]-c[1]<=hh+5]
        runs=[]
        for c in m:
            if runs and c[0]-runs[-1][-1][2]<=1: runs[-1].append(c)
            else: runs.append([c])
        g=[]; p=字幅
        for r2 in runs:
            if all(c[2]-c[0]<=1.25*p for c in r2) and not (len(r2)>1 and any(c[2]-c[0]<0.45*p for c in r2)): g+=[(*c,c[2]-c[0]) for c in r2]; continue
            if len(r2)==1 and 三角(a,r2[0]): g.append((*r2[0],r2[0][2]-r2[0][0])); continue
            x0=r2[0][0]; x1=max(c[2] for c in r2); y0=min(c[1] for c in r2); y1=max(c[3] for c in r2); n=max(1,round((x1-x0+1)/p))
            if n>7: continue
            for k in range(n): g.append((x0+round((x1-x0)*k/n),y0,x0+round((x1-x0)*(k+1)/n),y1,x1-x0))
        out.append((ym,g))
    return s,out,xr
def 絵(a,c):
    im=Image.fromarray((a[c[1]:c[3],c[0]:c[2]]*255).astype(np.uint8)); h=c[3]-c[1]; w=c[2]-c[0]
    cv=Image.new('L',(20,28)); w2=min(20,max(1,round(w*24/max(h,18)))); im=im.resize((w2,min(28,round(h*24/max(h,18)))),Image.BOX); cv.paste(im,((20-w2)//2,(28-im.height)//2)); return np.asarray(cv).astype(np.uint8)
if __name__=='__main__':
    out=[]
    for f in sorted(glob.glob(sys.argv[1]+'/p-*.pbm')):
        A=~np.array(Image.open(f).convert('1')); W=A.shape[1]
        mid=W//2
        for side,(x0,x1) in enumerate(((0,mid),(mid,W))):
            a=A[:,x0:x1]
            if '00791462' in _本:
                q=os.environ.get('CLOSE','1,1').split(',')
                a=nd.binary_closing(a,np.ones((int(q[0]),int(q[1]))))
            r=半分(a,f)
            if r is None: continue
            s,rows,_=r
            for ym,g in rows:
                out.append((os.path.basename(f)[2:-4],side,s,ym,[(c,絵(a,c)) for c in g]))
    pickle.dump(out,open(sys.argv[2],'wb')); print(sys.argv[1],len(out),sum(len(r[4]) for r in out))
