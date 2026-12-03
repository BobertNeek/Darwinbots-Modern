"""Bake the fictional phase-contrast plate. Build-time art tool only (NumPy, Pillow, SciPy).
Run from any directory: python modern/desktop/art/microscopy.py [--proof /tmp/proof.png].
Each transparent relief tile sits on its *native* lineage color at runtime.
"""
import argparse
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import distance_transform_edt, gaussian_filter

OUT = Path(__file__).resolve().parents[1] / "src/Darwinbots.Desktop/Assets/Microscopy"
N = 192
p = (np.arange(N) + .5) * 2 / N - 1
x, y = np.meshgrid(p, p)
t = np.linspace(0, 2 * np.pi, 144, endpoint=False)
cs, sn = np.cos(t), np.sin(t)


def contour(kind):
    if kind == 0:   # A soft, blunt-ended rod with a slight waist.
        a = .93 * np.sign(cs) * abs(cs) ** .73
        b = .59 * np.sign(sn) * abs(sn) ** .87 * (.91 + .09 * np.cos(2*t))
        return a, b + .08 * cs * cs
    if kind == 1:   # An arched swimmer; space under the arch reads even without color.
        return .94 * cs, .52 * sn - .26 * (1 - cs * cs) + .34 * cs * cs
    if kind == 2:   # A plump trifold lens.
        k = .82 + .105 * np.cos(3*t - .35) + .028 * np.sin(2*t)
        return k * cs, k * sn
    if kind == 3:   # A slender glass spindle with uneven poles.
        return .97 * cs, .60 * sn * (.75 + .25 * sn ** 2) + .06 * cs
    # A crystalline packet with six short radial prongs, not a cell.
    k = .48 + .12 * (np.cos(6*t)+1)/2 + .31 * np.maximum(0,np.cos(6*t)) ** 12
    return k * cs, k * sn


def inclusion(cx, cy, rx, ry, angle=0):
    a, b = x-cx, y-cy
    d = ((a*np.cos(angle)+b*np.sin(angle))/rx)**2 + ((b*np.cos(angle)-a*np.sin(angle))/ry)**2
    return np.exp(-d * 1.7), np.exp(-((np.sqrt(d)-1)/.25)**2)


def plate(kind):
    a,b = contour(kind)
    coords = list(zip((a+1)*N/2, (b+1)*N/2))
    field = Image.new('L',(N,N))
    ImageDraw.Draw(field).polygon(coords, fill=255)
    mask = np.asarray(field)/255
    depth = distance_transform_edt(mask)*2/N
    # Two glass interfaces: edge diffraction, grazing light and a soft central volume.
    volume = gaussian_filter(np.sqrt(np.clip(depth,0,1)), 1.4)
    vy,vx = np.gradient(volume, 2/N)
    lighting = (vx*.53+vy*.78)
    grey = -.14 + .28*lighting + .12*np.exp(-((depth-.078)/.024)**2)
    grey -= .27*np.exp(-((depth-.037)/.017)**2)
    grey += .10*np.exp(-((depth-.117)/.021)**2)
    rng=np.random.default_rng(188+kind)
    grey += gaussian_filter(rng.normal(0,1,(N,N)),.85)*.045
    grey += gaussian_filter(rng.normal(0,1,(N,N)),4)*.25
    inside = np.clip((depth-.12)/.08,0,1)
    inner=np.zeros_like(x)
    if kind in (0,1,2):
        # Sinuous chromatin folds sit below the rim; clustered droplets catch the light.
        flow = (-.14 if kind==1 else .02) + .05*np.sin(8*x+kind) + .085*np.sin(12*x+1.2) + .07*x
        # Overlapping translucent curls, never a printed sine wave.
        curls = [(-.16,-.035,.26,.082,-.28),(.085,.025,.18,.065,-.77)]
        if kind==2: curls=[(-.12,-.04,.22,.145,-.6),(.045,.085,.17,.16,.3),(.22,-.21,.14,.10,-.2)]
        for cx,cy,rx,ry,turn in curls:
            mid,rim=inclusion(cx,cy-(.12 if kind==1 else 0),rx,ry,turn)
            inner += -.14*mid-.19*rim

        streak = np.exp(-((y-flow)/.037)**2) * np.exp(-((x+.03)/.56)**4)
        inner += (.085 if kind!=2 else .025)*np.exp(-((y-flow+.039)/.028)**2)*np.exp(-(x/.52)**4) - (.16 if kind!=2 else .035)*streak
        for cx,cy,rx,ry in [(-.42,-.24,.15,.11),(.34,-.19,.12,.14),(.47,.15,.11,.12),(-.21,.24,.16,.11),(-.61,.03,.08,.09)]:
            if kind==1: cy-=.10
            mid,rim=inclusion(cx,cy,rx,ry,.52)
            inner += -.29*mid+.15*rim
            inner += .21*inclusion(cx-.025,cy-.028,rx*.35,ry*.35)[0]
    elif kind==3:
        # Nested tilted ribs distinguish the photosynthetic bodies at medium scale.
        for i in range(-3,4):
            mid,rim=inclusion(i*.175, .07*i/3,.054,.275*(1-abs(i)*.095),-.41)
            inner += -.36*mid+.14*rim
    else:
        angle=np.arctan2(y,x)
        inner += .27*np.cos(3*angle-.4)*(1-np.clip(np.hypot(x,y)/.48,0,1))
        hexnorm=np.maximum(abs(y), np.maximum(abs(.866*x+.5*y),abs(.866*x-.5*y)))
        inner += .43*np.exp(-((hexnorm-.25)/.03)**2)
    grey = np.clip(grey + inside*inner, -.78, .86)
    rgb=np.where((grey>0)[:,:,None],[253,255,246],[8,25,35])
    rgba=np.dstack((rgb, np.rint(255*abs(grey)*mask))).astype('uint8')
    # A fine trailing ribbon folds around the rear pole, inside the clickable disc.
    # Its highlight and offset dark edge stay readable on both light and dark slides.
    if kind in (0, 1):
        tail = Image.new('RGBA', (N,N))
        u = np.linspace(0,1,64)
        xx = -.87 - .105*np.sin(u*2.2) + .39*u*u
        yy = (.09 if kind==0 else .25) - .82*u + .055*np.sin(u*10)
        xy = list(zip((xx+1)*N/2,(yy+1)*N/2))
        pen=ImageDraw.Draw(tail)
        pen.line([(q+1,r+1) for q,r in xy], fill=(12,28,33,120), width=3)
        pen.line(xy, fill=(232,249,240,150), width=2)
        tile=Image.alpha_composite(tail,Image.fromarray(rgba))
    else:
        tile=Image.fromarray(rgba)
    d='M'+' L'.join(f'{u:.3f},{v:.3f}' for u,v in zip(a,b))+' Z'
    return d,tile,field


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--proof',type=Path)
    opts=parser.parse_args()
    atlas=Image.new('RGBA',(N*5,N))
    proof=Image.new('RGB',(N*5,N),(15,32,42))
    paths=[]
    for i,pigment in enumerate(['#62c2c1','#e3a25e','#bba2d8','#8ebf76','#e79495']):
        d,tile,mask=plate(i)
        paths.append(d)
        atlas.paste(tile,(i*N,0))
        proof.paste(pigment,(i*N,0,(i+1)*N,N),mask)
        proof.paste(tile,(i*N,0),tile)
    OUT.mkdir(parents=True,exist_ok=True)
    (OUT/'contours.txt').write_text('\n'.join(paths)+'\n',encoding='ascii')
    atlas.save(OUT/'relief.png',optimize=True)
    if opts.proof: proof.save(opts.proof)
