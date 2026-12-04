"""Author the fictional optical-relief atlas (NumPy, Pillow, SciPy; never run during the game).

python modern/desktop/art/microscopy.py [--proof proof.png]
Cells carry their native lineage pigment. The atlas supplies light and shadow, not a baked-in species colour.
"""
import argparse
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import distance_transform_edt, gaussian_filter

OUT = Path(__file__).resolve().parents[1] / "src/Darwinbots.Desktop/Assets/Microscopy"
N = 256                      # A macro body is at most 240 screen pixels across.
p = (np.arange(N) + .5) * 2 / N - 1
x, y = np.meshgrid(p, p)
t = np.linspace(0, 2 * np.pi, 160, endpoint=False)
cs, sn = np.cos(t), np.sin(t)


def bead_union(beads):
    """The radially connected union of round pods. Tiny smoothing at each weld."""
    edge=np.zeros_like(t)
    for cx,cy,r in beads:
        a=cx*cs+cy*sn
        d=r*r-cx*cx-cy*cy+a*a
        edge=np.maximum(edge,np.where(d>=0,a+np.sqrt(np.maximum(0,d)),0))
    edge=gaussian_filter(edge,.78,mode='wrap')
    return edge*cs,edge*sn


def tube(a,b,r):
    """Sweep a round-capped, sometimes tapered capsule over a centerline."""
    turn=np.arctan2(np.gradient(b),np.gradient(a))
    nx,ny=-np.sin(turn),np.cos(turn)
    forward=np.linspace(turn[-1]+np.pi/2,turn[-1]-np.pi/2,45)[1:-1]
    rear=np.linspace(turn[0]-np.pi/2,turn[0]-3*np.pi/2,45)[1:-1]
    return (np.r_[a+r*nx,a[-1]+r[-1]*np.cos(forward),(a-r*nx)[::-1],a[0]+r[0]*np.cos(rear)],
            np.r_[b+r*ny,b[-1]+r[-1]*np.sin(forward),(b-r*ny)[::-1],b[0]+r[0]*np.sin(rear)])


COCCI=[(-.34,-.04,.48),(.31,-.27,.43),(.33,.39,.45),(-.29,.43,.36)]
BEADS=[(-.56,-.03,.36),(-.10,.03,.43),(.33,-.05,.37),(.60,.11,.31)]


def contour(kind):
    u=np.linspace(-1,1,100)
    if kind==0:   # Bacillus: plump capsule with subtly swollen poles.
        return tube(.55*u,.055*np.sin(u*2),.40+.04*u*u+.018*u)
    if kind==1:   # Vibrio: a bent, tapered tube rather than a flat triangular wedge.
        return tube(.65*u,.38*u*u-.18+.10*u,.245-.038*u+.025*np.sin(u*np.pi))
    if kind==2:   # Cocci: a compact clover of four plump pods.
        return bead_union(COCCI)
    if kind==3:   # The game's photosynthetic cells: swollen, gourd-like glass pod.
        k=1+.057*np.cos(5*t-.4)
        return .91*k*cs,.66*k*sn*(.82+.18*np.abs(sn))+.08*cs
    if kind==5:   # An occasional alternating wave, rounded all the way around.
        return tube(.68*u,.33*np.sin(u*np.pi*.98),.25-.037*u*u)
    if kind==6:   # A soft chain, continuous but visually segmented.
        return bead_union(BEADS)
    # Preserve the crystalline courier's prior silhouette: it isn't a cell.
    k=.48+.11*(np.cos(6*t)+1)/2+.29*np.maximum(0,np.cos(6*t))**8
    return k*cs,k*sn

def profile(cx,cy,rx,ry,tilt=0):
    dx,dy=x-cx,y-cy
    return np.hypot((dx*np.cos(tilt)+dy*np.sin(tilt))/rx, (dy*np.cos(tilt)-dx*np.sin(tilt))/ry)


def ring(d,position,width):
    return np.exp(-((d-position)/width)**2)


def curved_band(path, width):
    canvas=Image.new('L',(N,N))
    ImageDraw.Draw(canvas).line(list(zip((path[0]+1)*N/2,(path[1]+1)*N/2)),fill=255,width=1)
    return np.exp(-(distance_transform_edt(np.asarray(canvas)==0)/(width*N/2))**2)


def waterdrop(cx,cy,rx,ry,tilt):
    d=profile(cx,cy,rx,ry,tilt)
    catch=profile(cx-.24*rx,cy-.29*ry,rx*.21,ry*.18,tilt)
    return -.22*np.exp(-d*d*1.75)-.23*ring(d,.84,.14)+.22*ring(d,1.03,.1)+.28*np.exp(-catch**2)


def plush(cx,cy,rx,ry,tilt):
    """Broad diffused light and a translucent pocket read at every objective."""
    d=profile(cx,cy,rx,ry,tilt)
    cap=profile(cx-.19*rx,cy-.30*ry,.67*rx,.28*ry,tilt)
    belly=profile(cx+.03*rx,cy+.41*ry,.83*rx,.31*ry,tilt)
    return (.18*np.exp(-d*d)-.28*ring(d,.94,.14)
            +.35*np.exp(-cap*cap)-.37*np.exp(-belly*belly))


def optical_material(kind, spent=False):
    a,b=contour(kind)
    field=Image.new('L',(N,N))
    ImageDraw.Draw(field).polygon(list(zip((a+1)*N/2,(b+1)*N/2)),fill=255)
    mask=np.asarray(field)/255
    depth=(distance_transform_edt(mask)-distance_transform_edt(1-mask))*2/N
    # Interior volume, a paired cuticle and distinct dark/bright edge at grazing incidence.
    soft=gaussian_filter(depth,1.15)
    v,u=np.gradient(soft,2/N)
    rimlight=np.clip(.77*u+.63*v,-1,1)
    grey=-.09+.26*rimlight*np.exp(-np.maximum(depth,0)/.22)-.48*ring(depth,.032,.021)
    grey+=.68*ring(depth,.062,.012)+.16*ring(depth,.094,.021)-.25*ring(depth,.15,.018)
    grey+=.22*rimlight*ring(depth,.13,.05)
    # Correlated refractive grain confined to the interior; still frames remain still.
    rng=np.random.default_rng(415+kind)
    grain=rng.normal(size=x.shape)
    grey+=gaussian_filter(grain,1.1)*.055+gaussian_filter(grain,4)*.23
    if kind!=4:
        # An opalescent slab with a soft top light. Large accents instead of
        # grain hidden at motion scale: body first, then a couple of readable sacs.
        face=np.clip(depth/.16,0,1)
        grey=.04+.35*rimlight*np.exp(-np.maximum(depth,0)/.27)
        grey+=.31*ring(depth,.067,.034)-.30*ring(depth,.025,.018)
        grey+=.24*face*np.exp(-profile(-.36,-.27,.57,.31,-.23)**2)
        grey-=.24*face*np.exp(-profile(.25,.34,.70,.25,-.2)**2)
        grey+=gaussian_filter(grain,2.3)*.065
    inner=np.zeros_like(x)
    if spent:
        # Same material and silhouette, with the inner contents collapsed.
        # A folded membrane catches some residual light, but no living sacs.
        grey*=.79
        u=np.linspace(-1,1,200)
        pleat=-.08+.17*u+.073*np.sin(6*u+kind)+.027*np.sin(14*u+.6)
        inner-=.48*np.exp(-profile(.08,.08,.55,.21,-.28)**2)
        inner+=.20*np.exp(-profile(-.18,-.21,.48,.13,-.22)**2)
        for shift,width,strength in [(0,.061,1),(.158,.036,.68)]:
            hx=.63*u
            hy=pleat+shift+shift*.29*np.sin(4*u)
            inner+=strength*(-.69*curved_band((hx,hy),width)+.25*curved_band((hx,hy-.027),.015))
    elif kind==0:
        inner+=plush(-.24,-.03,.32,.26,.26)
        inner+=plush(.28,.05,.25,.25,-.28)
        for q in [(.48,-.12,.11,.086,.37),(-.49,.17,.09,.066,-.72),(.04,-.19,.078,.061,0)]:
            inner+=waterdrop(*q)*.72
    elif kind==1:
        u=np.linspace(-.80,.84,180)
        hx=.65*u
        hy=.38*u*u-.18+.10*u
        inner-=.24*curved_band((hx,hy+.05),.075)
        inner+=.35*curved_band((hx,hy-.067),.042)
        for q in [(-.4,-.05,.15,.13,.41),(-.04,-.09,.13,.09,-.27),(.32,-.02,.14,.09,.73)]:
            inner+=plush(*q)
    elif kind in (2,6):
        for cx,cy,r in COCCI if kind==2 else BEADS:
            inner+=plush(cx,cy,r*.94,r*.93,-.12)
            inner+=.34*np.exp(-profile(cx-r*.30,cy-r*.36,r*.25,r*.11,-.33)**2)
    elif kind==3:
        for q in [(-.37,-.02,.25,.30,.49),(-.01,-.09,.24,.36,.46),(.31,.01,.24,.33,.41)]:
            inner+=plush(*q)
        inner+=waterdrop(-.13,.27,.18,.09,-.14)*.64
    elif kind==5:
        u=np.linspace(-.87,.87,180)
        hx=.68*u
        hy=.33*np.sin(u*np.pi*.98)
        inner-=.31*curved_band((hx,hy+.07),.071)
        inner+=.35*curved_band((hx,hy-.07),.043)
        for q in [(-.46,-.26,.132,.10,-.17),(.03,.02,.105,.093,.45),(.43,.31,.11,.075,-.4)]:
            inner+=waterdrop(*q)*.76
    else:
        angle=np.arctan2(y,x)
        rad=np.hypot(x,y)
        # Broad directional facets and panel seams distinguish it from the cellular forms.
        wedge=(angle+np.pi/6)%(np.pi/3)-np.pi/6
        sector=np.floor((angle+np.pi/6)/(np.pi/3))
        grey+=.38*np.cos(sector*np.pi/3+.74)*(1-np.minimum(rad,1))
        inner+=.25*ring(rad*np.cos(wedge),.33,.030)-.27*ring(rad*np.cos(wedge),.28,.022)
        inner-=.26*ring(np.sin(wedge)*rad,0,.015)*np.clip((rad-.24)*8,0,1)
        inner+=.38*np.exp(-(profile(-.066,-.065,.11,.09,-.4)**2))
    grey=np.clip(grey+np.clip((depth-.094)/.058,0,1)*inner,-.90,.91)
    rgba=np.zeros((N,N,4),dtype='uint8')
    rgba[:,:,:3]=np.where((grey>0)[:,:,None],[244,255,234],[4,23,38])
    rgba[:,:,3]=np.rint(abs(grey)*mask*255)
    body=Image.fromarray(rgba)
    # One pre-baked soft diffraction halo: no multi-pass blur or per-individual allocations.
    opacity=np.clip(.21*ring(depth,-.020,.015)+.055*ring(depth,-.044,.025),0,1)*(1-mask)
    outer=Image.new('RGBA',(N,N),(153,221,222,0))
    outer.putalpha(Image.fromarray(np.uint8(255*opacity)))
    if not spent and kind in (0,1,5):
        u=np.linspace(0,1,100)
        start=.09 if kind==0 else .16 if kind==1 else -.15
        for offset in [-.06,.06]:
            hx=-.80-.16*np.sin(u*2.6)+.37*u*u
            hy=start-.74*u+.063*np.sin(u*10)+offset*np.sin(u*np.pi)
            xy=list(zip((hx+1)*N/2,(hy+1)*N/2))
            ImageDraw.Draw(outer).line(xy,fill=(190,231,221,171),width=2)
    d='M'+' L'.join(f'{u:.3f},{v:.3f}' for u,v in zip(a,b))+' Z'
    return d,Image.alpha_composite(outer,body),field


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--proof',type=Path)
    opts=parser.parse_args()
    pigments=['#54cbbd','#efad6e','#cd9ae6','#b1db75','#ec9c89','#7bb9f3','#e8a0bc']
    count=len(pigments)
    atlas=Image.new('RGBA',(N*count,N*2))
    proof=Image.new('RGB',atlas.size,(22,41,51))
    paths=[]
    for row in range(2):
        for i,pigment in enumerate(pigments):
            if row and i==4: continue # A crystalline packet is not a retained cell.
            d,tile,mask=optical_material(i,spent=bool(row))
            if not row: paths.append(d)
            else: pigment='#ffffff'
            dest=(i*N,row*N)
            atlas.paste(tile,dest)
            proof.paste(pigment,(*dest,dest[0]+N,dest[1]+N),mask)
            proof.paste(tile,dest,tile)
    OUT.mkdir(parents=True,exist_ok=True)
    (OUT/'contours.txt').write_text('\n'.join(paths)+'\n',encoding='ascii')
    atlas.save(OUT/'relief.png', optimize=True)
    # Minifying a full inspection tile in a single sample makes bright membranes
    # sparkle and dark inclusions vanish. Filter each tile in isolation so the
    # neighbouring lineage never bleeds across the edge of a mip.
    for name, pixels in [('overview',24),('colony',72)]:
        strip=Image.new('RGBA',(pixels*count,pixels*2))
        for row in range(2):
            for i in range(count):
                source=atlas.crop((i*N,row*N,(i+1)*N,(row+1)*N))
                tile=source.resize((pixels,pixels),Image.Resampling.LANCZOS)
                if name=='overview':
                    tile.putalpha(tile.getchannel('A').point(lambda a: round(a*.84)))
                strip.paste(tile,(i*pixels,row*pixels))
        strip.save(OUT/f'relief-{name}.png',optimize=True)
    if opts.proof: proof.save(opts.proof)
