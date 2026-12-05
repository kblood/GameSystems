"""Layered gunshot banks for the gunshot-audio extension (lane S1). Original procedural synthesis, CC0-1.0.

Every file is rendered here from seeded noise and simple physical models; nothing is recorded or sampled from elsewhere.

  crack_<bank>_NN.ogg   muzzle blast transient: Friedlander pressure pulse + turbulent noise burst (+ ballistic N-wave
                        for supersonic rifles), ground reflection, soft saturation
  body_<bank>_NN.ogg    low-mid boom: resonant filtered noise at the bank's body frequency, a falling "thump" chirp,
                        the mid "bark" band and an optional sub, ground reflection, soft saturation
  mech_<mechanism>_NN   slide, carrier, cylinder, pump or bolt-action events (modal metal clicks, friction noise)
                        plus the ejected casing landing (ringing brass modes, two to three bounces)
  tail_<env>_NN.ogg     stereo environment tail: a generic shot convolved OFFLINE with a generated impulse response
                        (street canyon slap-back, open-area rolling echo, indoor room); the direct sound is excluded

Usage:  python audio/synth_gunshots.py [--out audio/gunshots] [--wav]
Needs numpy, scipy and soundfile (libsndfile with Vorbis). Deterministic: the same script writes the same PCM.
"""
import argparse
import hashlib
import json
import os
import sys

import numpy as np
import soundfile as sf
from scipy import signal

SR = 48000
C = 343.0

# ---------------------------------------------------------------------------------------------------------- banks
# Body/crack parameters per sound kind. T: Friedlander positive phase (s); tau: noise burst decay (s); hp: crack noise
# high-pass (Hz); f0: body resonance (Hz); btau: body decay (s); bark: mid band centre (Hz); sub: sub level; nwave:
# ballistic crack level (supersonic); muffle: suppressor low-pass on the blast (Hz, 0 = none); drive: saturation.
BANKS = {
    'pistol':            dict(T=.00035, tau=.0032, hp=1200, f0=170, btau=.060, bark=780, bwidth=.9, sub=.0, nwave=0, muffle=0, drive=2.4, crackLen=.09, bodyLen=.45),
    'magnum':            dict(T=.00050, tau=.0045, hp=1000, f0=125, btau=.095, bark=640, bwidth=.8, sub=.25, nwave=0, muffle=0, drive=2.8, crackLen=.10, bodyLen=.60),
    'revolver':          dict(T=.00048, tau=.0050, hp=950, f0=118, btau=.100, bark=600, bwidth=.8, sub=.25, nwave=0, muffle=0, drive=2.8, crackLen=.11, bodyLen=.60, gap=.5),
    'smg':               dict(T=.00030, tau=.0026, hp=1400, f0=185, btau=.042, bark=860, bwidth=1.0, sub=.0, nwave=0, muffle=0, drive=2.2, crackLen=.07, bodyLen=.32),
    'shotgun':           dict(T=.00085, tau=.0065, hp=850, f0=92, btau=.150, bark=520, bwidth=.7, sub=.45, nwave=0, muffle=0, drive=3.0, crackLen=.12, bodyLen=.80),
    'rifle':             dict(T=.00026, tau=.0022, hp=2000, f0=145, btau=.085, bark=900, bwidth=.9, sub=.2, nwave=.55, muffle=0, drive=2.6, crackLen=.08, bodyLen=.55),
    'rifle-heavy':       dict(T=.00032, tau=.0030, hp=1700, f0=108, btau=.120, bark=700, bwidth=.8, sub=.4, nwave=.6, muffle=0, drive=2.9, crackLen=.09, bodyLen=.70),
    'sniper':            dict(T=.00036, tau=.0036, hp=1500, f0=92, btau=.170, bark=620, bwidth=.7, sub=.55, nwave=.7, muffle=0, drive=3.0, crackLen=.10, bodyLen=.90),
    'suppressed-pistol': dict(T=.00090, tau=.0040, hp=500, f0=230, btau=.030, bark=1100, bwidth=1.2, sub=.0, nwave=0, muffle=2400, drive=1.4, crackLen=.06, bodyLen=.22),
    'suppressed-rifle':  dict(T=.00070, tau=.0035, hp=700, f0=190, btau=.040, bark=1000, bwidth=1.1, sub=.0, nwave=.45, muffle=3000, drive=1.5, crackLen=.06, bodyLen=.28),
}
MECHANISMS = ['slide', 'carrier', 'cylinder', 'pump', 'bolt']
ENVIRONMENTS = {  # takes are three widths / variants of each
    'street': [dict(width=16), dict(width=22), dict(width=30)],
    'open': [dict(seed=1), dict(seed=2), dict(seed=3)],
    'indoor': [dict(room=(7, 5, 3.0)), dict(room=(10, 7, 3.4)), dict(room=(5, 4, 2.7))],
}
TAKES = 3


def rng_for(*keys):
    digest = hashlib.sha256('/'.join(map(str, keys)).encode()).digest()
    return np.random.default_rng(int.from_bytes(digest[:8], 'little'))


def t_axis(seconds):
    return np.arange(int(round(seconds * SR))) / SR


def butter(kind, freq, x, order=2):
    nyq = SR / 2
    if kind == 'band':
        lo, hi = freq
        sos = signal.butter(order, [max(10, lo) / nyq, min(hi, nyq * .98) / nyq], btype='bandpass', output='sos')
    else:
        sos = signal.butter(order, min(freq, nyq * .98) / nyq, btype='lowpass' if kind == 'low' else 'highpass', output='sos')
    return signal.sosfilt(sos, x)


def resonator(x, freq, q):
    """Two-pole band-pass (constant peak gain) at freq with quality q."""
    b, a = signal.iirpeak(freq / (SR / 2), q)
    return signal.lfilter(b, a, x)


def delay(x, seconds, gain):
    n = int(round(seconds * SR))
    y = np.zeros_like(x)
    if n < len(x):
        y[n:] = x[:len(x) - n] * gain
    return y


def ground(x, rng, lp=6000):
    """Add the ground reflection a shooter's ears get 2.5 to 4.5 ms after the blast (comb colouring, like real shots)."""
    return x + butter('low', lp, delay(x, rng.uniform(.0025, .0045), rng.uniform(.35, .55)))


def saturate(x, drive):
    return np.tanh(drive * x) / np.tanh(drive)


def fade_out(x, seconds=.01):
    n = min(len(x), int(seconds * SR))
    x[-n:] *= np.linspace(1, 0, n) ** 2
    return x


def normalise(x, peak_db=-1.0):
    peak = np.max(np.abs(x))
    return x * (10 ** (peak_db / 20) / peak) if peak > 0 else x


# ---------------------------------------------------------------------------------------------------------- layers
def crack(bank, take):
    p = BANKS[bank]
    rng = rng_for('crack', bank, take)
    j = lambda spread: 1 + rng.uniform(-spread, spread)
    t = t_axis(p['crackLen'])
    T, tau = p['T'] * j(.15), p['tau'] * j(.18)
    # Friedlander blast wave: sharp rise, positive phase of length T, then the longer negative phase.
    fried = np.where(t < 12 * T, (1 - t / T) * np.exp(-1.8 * t / T), 0.0)
    fried = butter('low', 16000, fried)
    # Turbulent muzzle gas: broadband noise, near-instant attack, fast decay; a slower second decay for the gas jet.
    noise = rng.standard_normal(len(t))
    burst = butter('high', p['hp'] * j(.1), noise) * (np.exp(-t / (tau * 1.4)) + .3 * np.exp(-t / (tau * 5)))
    burst *= 1 - np.exp(-t / .00012)
    x = .9 * fried + .75 * burst / (np.max(np.abs(burst)) + 1e-9)
    if p['nwave']:  # supersonic bullet: an N-wave of ~0.3 ms just ahead of the blast
        n_len = .00028 * j(.1)
        nw = np.where(t < n_len, 1 - 2 * t / n_len, 0.0)
        x += p['nwave'] * np.roll(nw, int(.0004 * SR))
    if p.get('gap'):  # revolver cylinder gap: an extra sideways hiss
        x += p['gap'] * .35 * butter('band', (3000, 9000), rng.standard_normal(len(t))) * np.exp(-t / .006)
    if p['muffle']:  # a suppressor strips the blast to a low "thup"
        x = butter('low', p['muffle'] * j(.1), x, 3) * 1.6
        if p['nwave']:
            nw = np.where(t < .00028, 1 - 2 * t / .00028, 0.0)
            x += p['nwave'] * .8 * np.roll(nw, int(.0003 * SR))
    x = ground(x, rng)
    x = saturate(x / np.max(np.abs(x)), p['drive'])
    return normalise(fade_out(x, .015))


def body(bank, take):
    p = BANKS[bank]
    rng = rng_for('body', bank, take)
    j = lambda spread: 1 + rng.uniform(-spread, spread)
    t = t_axis(p['bodyLen'])
    f0, btau = p['f0'] * j(.08), p['btau'] * j(.15)
    attack = 1 - np.exp(-t / .0006)
    env = attack * np.exp(-t / btau)
    noise = rng.standard_normal(len(t))
    # The boom: noise rung through a low resonance plus low-passed noise (the bulk of a close shot's energy).
    boom = resonator(noise, f0, 1.6) * 1.0 + butter('low', f0 * 3.2, noise) * .45
    boom = boom / (np.max(np.abs(boom)) + 1e-9) * env
    # The thump: a pitch-falling sine, like the pressure push in the chest.
    freq = f0 * (1 + 1.3 * np.exp(-t / .010))
    thump = np.sin(2 * np.pi * np.cumsum(freq) / SR) * attack * np.exp(-t / (btau * .55))
    # The bark: the mid band (500-1200 Hz) that makes a handgun read as a gunshot rather than a drum.
    bark = resonator(noise, p['bark'] * j(.08), p['bwidth'] * 2.2)
    bark = bark / (np.max(np.abs(bark)) + 1e-9) * attack * np.exp(-t / (btau * .5))
    # presence: the 1.5-5 kHz splash of the blast through the first tens of milliseconds
    presence = butter('band', (1500, 5000), noise)
    presence = presence / (np.max(np.abs(presence)) + 1e-9) * attack * np.exp(-t / .018)
    x = .9 * boom + .5 * thump + 1.1 * bark + .35 * presence
    if p['sub']:
        fs = f0 * .5
        x += p['sub'] * np.sin(2 * np.pi * fs * t + rng.uniform(0, .5)) * attack * np.exp(-t / (btau * 1.5))
    if p['muffle']:
        x = butter('low', p['muffle'] * .9, x, 2)
    x = ground(x, rng, lp=2500)
    x = saturate(x / np.max(np.abs(x)), p['drive'] * .8)
    return normalise(fade_out(x, .06))


def modal_click(length, at, modes, rng, level=1.0, noise=.5, lp=12000):
    """A metal-on-metal impact: a short excitation through a few decaying modes (freq Hz, decay s, amp)."""
    t = t_axis(length)
    out = np.zeros(len(t))
    start = int(at * SR)
    if start >= len(t):
        return out
    tt = t[: len(t) - start]
    hit = np.zeros(len(tt))
    for f, d, a in modes:
        f *= 1 + rng.uniform(-.04, .04)
        hit += a * np.sin(2 * np.pi * f * tt + rng.uniform(0, 6.28)) * np.exp(-tt / d)
    exc = butter('high', 1500, rng.standard_normal(len(tt))) * np.exp(-tt / .0007)
    hit = hit * (1 - np.exp(-tt / .00008)) + noise * exc
    out[start:] = butter('low', lp, hit) * level
    return out


def friction(length, at, dur, band, rng, level=1.0):
    t = t_axis(length)
    out = np.zeros(len(t))
    s, n = int(at * SR), int(dur * SR)
    n = min(n, len(t) - s)
    if n <= 0:
        return out
    env = np.sin(np.linspace(0, np.pi, n)) ** .7
    out[s:s + n] = butter('band', band, rng.standard_normal(n)) * env * level
    return out


def casing(length, at, rng, brass=(4100, 6300, 8800), level=.28, dull=False):
    """An ejected case landing on pavement: two or three bounces, each quieter and sooner."""
    out = np.zeros(int(round(length * SR)))
    when, amp = at, level
    for _ in range(rng.integers(2, 4)):
        if dull:  # a plastic shotgun hull: a dull tap, little ring
            out += modal_click(length, when, [(820, .012, 1), (1900, .006, .5)], rng, amp, noise=.8, lp=5000)
        else:
            out += modal_click(length, when, [(brass[0], .032, 1), (brass[0] * 1.53, .024, .7), (brass[1] * 1.21, .018, .5), (brass[2], .012, .4)], rng, amp, noise=.45)
        when += rng.uniform(.05, .11) * (amp / level)
        amp *= rng.uniform(.35, .55)
    return out


def mech(kind, take):
    rng = rng_for('mech', kind, take)
    j = lambda spread: 1 + rng.uniform(-spread, spread)
    if kind == 'slide':
        L = .95
        x = modal_click(L, .006 * j(.2), [(2300, .008, 1), (3700, .006, .7), (5200, .004, .5)], rng, .8)
        x += modal_click(L, .031 * j(.15), [(1500, .012, 1), (2900, .010, .8), (4400, .006, .5)], rng, 1.0)
        x += butter('low', 450, modal_click(L, .031, [(220, .010, 1)], rng, .8, noise=0))
        x += casing(L, rng.uniform(.42, .62), rng)
    elif kind == 'carrier':
        L = 1.05
        x = modal_click(L, .004 * j(.2), [(1100, .015, 1), (1900, .012, .8), (3300, .008, .5)], rng, .9)
        x += modal_click(L, .024 * j(.15), [(900, .018, 1), (2100, .012, .7), (3900, .007, .4)], rng, 1.0)
        x += modal_click(L, .006, [(380, .05, 1)], rng, .12, noise=0)  # buffer spring
        x += casing(L, rng.uniform(.50, .72), rng, brass=(3300, 5100, 7400), level=.4)
    elif kind == 'cylinder':
        L = .35
        x = modal_click(L, .0, [(3100, .006, 1), (5600, .004, .6)], rng, .45)
        x += modal_click(L, .12 * j(.15), [(2600, .007, 1), (4300, .005, .6)], rng, .55)
    elif kind == 'pump':
        L = 1.25
        back = .30 * j(.1)
        x = friction(L, back, .07, (1300, 3200), rng, .35)
        x += modal_click(L, back + .07, [(900, .02, 1), (1800, .014, .8), (3000, .009, .5)], rng, 1.0)
        fwd = back + .16 * j(.1)
        x += friction(L, fwd, .05, (1500, 3600), rng, .3)
        x += modal_click(L, fwd + .05, [(760, .022, 1), (1600, .015, .8), (2800, .009, .5)], rng, 1.1)
        x += casing(L, back + rng.uniform(.55, .7), rng, level=.45, dull=True)
    elif kind == 'bolt':
        L = 1.6
        lift = .55 * j(.08)
        x = modal_click(L, lift, [(2400, .006, 1), (4100, .005, .6)], rng, .6)
        x += friction(L, lift + .04, .1, (1100, 2800), rng, .3)
        x += modal_click(L, lift + .15, [(1200, .015, 1), (2600, .01, .6)], rng, .9)
        x += casing(L, lift + rng.uniform(.4, .5), rng, brass=(3000, 4800, 7000), level=.4)
        x += friction(L, lift + .3, .08, (1100, 2800), rng, .28)
        x += modal_click(L, lift + .39, [(1000, .018, 1), (2300, .012, .7)], rng, 1.0)
        x += modal_click(L, lift + .47, [(2200, .007, 1), (3900, .005, .6)], rng, .7)
    else:
        raise ValueError(kind)
    return normalise(fade_out(x, .02))


# ---------------------------------------------------------------------------------------------------------- tails
def excitation(rng):
    """The generic dry shot the tails are rendered from: a mid-weight crack + body."""
    c = crack('pistol', 0)
    b = butter('high', 160, body('smg', 1))
    x = np.zeros(len(b))
    x[:len(c)] += 1.0 * c
    x += .55 * b
    return x / np.max(np.abs(x))


def street_ir(width, rng, length=1.9):
    """Parallel facades either side of the listener: image sources give the flutter of slap-backs, each bounce losing
    highs, then a diffuse decay from the rest of the street (windows, cars, far facades)."""
    n = int(length * SR)
    ir = np.zeros(n)
    # Walls at x = 0 and x = width; the shooter at s, the listener 0.4 m beside it. Images of s: 2nW + s (order |2n|)
    # and 2nW - s (order |2n - 1|).
    s = width * (.5 + rng.uniform(-.25, .25))
    listener = s + .4
    for n_ in range(-20, 21):
        for sign in (1, -1):
            img = 2 * n_ * width + sign * s
            order = abs(2 * n_) if sign == 1 else abs(2 * n_ - 1)
            if order == 0 or order > 24:
                continue
            d = abs(img - listener) + rng.uniform(-.3, .3)
            delay_s = d / C
            if delay_s >= length - .05:
                continue
            g = (.82 ** order) * (6.0 / (6.0 + d))
            k = int(delay_s * SR)
            # each bounce smears and darkens: a short burst low-passed by order
            burst_len = int((.0006 + .0009 * order) * SR)
            burst = rng.standard_normal(burst_len) * np.hanning(burst_len)
            burst = butter('low', max(900, 9000 / (1 + .55 * order)), burst)
            burst = burst / (np.max(np.abs(burst)) + 1e-9) * g
            end = min(n, k + burst_len)
            ir[k:end] += burst[: end - k]
    t = np.arange(n) / SR
    first = width * .5 / C
    rt60 = 1.25 + width / 60
    diffuse = rng.standard_normal(n) * np.exp(-6.9 * t / rt60) * (1 - np.exp(-np.maximum(0, t - first) / .04)) * (t > first)
    # darker as it decays: blend a bright and a dark copy
    bright, dark = butter('low', 5000, diffuse), butter('low', 1200, diffuse)
    w = np.exp(-t / .25)
    ir += .055 * (bright * w + dark * (1 - w))
    return ir


def open_ir(seed, rng, length=3.2):
    """Open ground: the sound rolls away. A few sparse echoes from far structures or terrain, and a long, dark,
    slowly swelling rumble (the 'rolling thunder' of a shot across open land)."""
    n = int(length * SR)
    ir = np.zeros(n)
    t = np.arange(n) / SR
    for _ in range(rng.integers(3, 6)):
        when = rng.uniform(.12, 1.2)
        k = int(when * SR)
        bl = int(rng.uniform(.004, .02) * SR)
        burst = butter('low', rng.uniform(900, 2200), rng.standard_normal(bl) * np.hanning(bl))
        g = rng.uniform(.10, .35) * (1.2 - when * .6)
        ir[k:k + bl] += burst / (np.max(np.abs(burst)) + 1e-9) * g
    swell = (1 - np.exp(-t / .18)) * np.exp(-6.9 * t / 2.8)
    mod = 1 + .5 * np.sin(2 * np.pi * rng.uniform(.6, 1.4) * t + rng.uniform(0, 6)) * np.sin(2 * np.pi * .37 * t)
    rumble = butter('low', 650, rng.standard_normal(n), 2) * swell * mod
    ir += .06 * rumble / (np.max(np.abs(rumble)) + 1e-9) * 6
    return ir


def indoor_ir(room, rng, length=1.0):
    """A room: dense early reflections from the six surfaces (image sources up to order 3), a short dark decay."""
    lx, ly, lz = room
    n = int(length * SR)
    ir = np.zeros(n)
    src = np.array([lx * .4, ly * .5, 1.4])
    lis = src + np.array([.3, .2, .1])
    for i in range(-3, 4):
        for jj in range(-3, 4):
            for k in range(-2, 3):
                order = abs(i) + abs(jj) + abs(k)
                if order == 0 or order > 4:
                    continue
                img = np.array([
                    i * lx + (src[0] if i % 2 == 0 else lx - src[0]),
                    jj * ly + (src[1] if jj % 2 == 0 else ly - src[1]),
                    k * lz + (src[2] if k % 2 == 0 else lz - src[2]),
                ])
                d = np.linalg.norm(img - lis)
                kk = int(d / C * SR)
                if kk >= n:
                    continue
                ir[kk] += (.7 ** order) * (2.0 / (2.0 + d)) * rng.choice([-1, 1]) * rng.uniform(.8, 1)
    t = np.arange(n) / SR
    rt60 = .45 + .05 * (lx + ly) / 3
    diffuse = rng.standard_normal(n) * np.exp(-6.9 * t / rt60) * (1 - np.exp(-t / .012))
    ir += .09 * butter('low', 2600, diffuse)
    return butter('low', 4500, ir)


def tail(env, take):
    rng = rng_for('tail', env, take)
    params = ENVIRONMENTS[env][take]
    chans = []
    for ch in range(2):  # decorrelated left/right: each channel its own IR draw
        crng = rng_for('tail', env, take, ch)
        if env == 'street':
            ir = street_ir(params['width'], crng)
        elif env == 'open':
            ir = open_ir(params['seed'], crng)
        else:
            ir = indoor_ir(params['room'], crng)
        chans.append(signal.fftconvolve(excitation(crng), ir)[: len(ir)])
    x = np.stack(chans, axis=1)
    x = x / np.max(np.abs(x)) * 10 ** (-1 / 20)
    x[-int(.15 * SR):] *= np.linspace(1, 0, int(.15 * SR))[:, None] ** 2
    return x


# ---------------------------------------------------------------------------------------------------------- output
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--out', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), 'gunshots'))
    ap.add_argument('--wav', action='store_true', help='also write .wav next to each .ogg')
    args = ap.parse_args()
    os.makedirs(args.out, exist_ok=True)
    files = []

    def write(name, pcm, layer, bank, processing):
        path = os.path.join(args.out, name + '.ogg')
        sf.write(path, pcm.astype(np.float32), SR, format='OGG', subtype='VORBIS')
        if args.wav:
            sf.write(os.path.join(args.out, name + '.wav'), pcm.astype(np.float32), SR, subtype='PCM_16')
        files.append({
            'file': name + '.ogg', 'layer': layer, 'bank': bank, 'seconds': round(len(pcm) / SR, 3),
            'channels': 1 if pcm.ndim == 1 else pcm.shape[1], 'bytes': os.path.getsize(path),
            'sha256': hashlib.sha256(open(path, 'rb').read()).hexdigest(),
            'source': 'GameSystems audio/synth_gunshots.py (procedural synthesis, seeded)',
            'author': 'GameSystems contributors (OpenCity lane S1)', 'licence': 'CC0-1.0', 'processing': processing,
        })

    for bank in BANKS:
        for take in range(TAKES):
            write(f'crack_{bank}_{take + 1:02d}', crack(bank, take), 'crack', bank,
                  'Friedlander pulse + noise burst' + (' + N-wave' if BANKS[bank]['nwave'] else '') +
                  (' + suppressor low-pass' if BANKS[bank]['muffle'] else '') + ', ground reflection, tanh saturation, peak -1 dBFS, Vorbis')
            write(f'body_{bank}_{take + 1:02d}', body(bank, take), 'body', bank,
                  'resonant noise boom + falling thump + bark band' + (' + sub' if BANKS[bank]['sub'] else '') +
                  ', ground reflection, tanh saturation, peak -1 dBFS, Vorbis')
    for kind in MECHANISMS:
        for take in range(TAKES):
            write(f'mech_{kind}_{take + 1:02d}', mech(kind, take), 'mech', kind,
                  'modal metal clicks + friction noise + casing bounces, peak -1 dBFS, Vorbis')
    for env in ENVIRONMENTS:
        for take in range(TAKES):
            write(f'tail_{env}_{take + 1:02d}', tail(env, take), 'tail', env,
                  'generic dry shot convolved offline with a generated ' + env + ' impulse response (stereo, decorrelated), '
                  'direct sound excluded, peak -1 dBFS, Vorbis')

    manifest = {
        'schema': 'gamesystems.gunshot-banks.v1',
        'sampleRate': SR,
        'takes': TAKES,
        'licence': 'CC0-1.0',
        'note': 'Original procedural synthesis; no recordings. Regenerate with `python audio/synth_gunshots.py`.',
        'files': files,
    }
    with open(os.path.join(args.out, 'licences.json'), 'w', newline='\n') as fh:
        json.dump(manifest, fh, indent=1)
        fh.write('\n')
    total = sum(f['bytes'] for f in files)
    print(f'{len(files)} files, {total / 1024:.0f} KiB -> {args.out}')


if __name__ == '__main__':
    sys.exit(main())
