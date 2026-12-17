#!/usr/bin/env python3
"""Render the O.D.I.N. trailer soundtrack from noise, oscillators and shipped game WAVs.

    python3 tools/dev/make-trailer-audio.py mix.wav [--impact 299 --flash 375]
    python3 tools/dev/make-trailer-audio.py mix.wav --write-assets

Cue sheet (zero-based 30 fps frames, end exclusive), from the TRAILER probe:
    0     hull air and electrical idle
    60    capacitor charge, over the shoulder at 105
    120   discharge, camera alongside beam at 165
    300   contact and branching faults (pass N from "TRAILER hit fN seed=...")
    +75   fuse expires, white flash, pressure wave and ejecta
    465   hard cut to the station
    540   time ramp into the secondary splits
    630   ring wide, accelerating dust streams
    810   settled ring and drone
    900   end
Only the flash tracks --impact automatically. The camera edits stay on their marks.
Requires NumPy and SciPy. Output is stereo 48 kHz signed 16-bit PCM.
"""

import argparse
from pathlib import Path
import wave

import numpy as np
from scipy import ndimage, signal
from scipy.io import wavfile

RATE = 48000
FPS = 30
SAMPLES_PER_FRAME = RATE // FPS
SEED = 210071
SOUNDS = Path(__file__).resolve().parents[2] / "GameData/BDNukes/Sounds"
CHARGE, FIRE, IMPACT, FUSE = 60, 120, 300, 75
STATION, SPLITS, WIDE, HOLD, END = 465, 540, 630, 810, 900
ASSET_PEAK_DB = -2.2
# The dense, wide crackle can gain several dB on decoding lossy stereo AAC.
MIX_PEAK_DB = -4.6
TAU = 2 * np.pi


def timebase(seconds):
    return np.arange(round(seconds * RATE)) / RATE


def ramp(x):
    u = np.clip(x, 0, 1)
    return u * u * (3 - 2 * u)


def edges(t, attack, release):
    return ramp(t / attack) * ramp((t[-1] - t) / release)


def band(x, low, high):
    sos = signal.butter(2, [low, high], 'bandpass', fs=RATE, output='sos')
    return signal.sosfilt(sos, x, axis=0)


def unit(x):
    return x / max(1e-10, np.sqrt(np.mean(x * x)))


def noise(rng, t, low, high):
    return unit(band(rng.standard_normal(len(t)), low, high))


def phase(hz):
    return TAU / RATE * np.cumsum(hz)


def pan(x, position=0):
    """Mono to stereo. Keep equal power through moves from -1 to +1."""
    return x[:, None] * np.sqrt(1 + np.asarray(position)[..., None] * [-1, 1])


def add(dst, seconds, sound):
    start = round(seconds * RATE)
    n = min(len(sound), len(dst) - start)
    if n > 0:
        dst[start:start+n] += sound[:n]


def clip(name):
    with wave.open(str(SOUNDS / f'bdnukes_{name}.wav'), 'rb') as w:
        if (w.getsampwidth(), w.getnchannels()) != (2, 1):
            raise ValueError(f'{name} must be mono PCM16')
        x = np.frombuffer(w.readframes(w.getnframes()), '<i2') / 32768.
        return signal.resample_poly(x, RATE, w.getframerate())


def reflections(rng, dry, seconds, send):
    """Two decorrelated impulse responses, with early taps and a dark diffuse tail."""
    t = timebase(seconds)
    source = band(dry.mean(axis=1), 125, 7800)
    out = dry.copy()
    for channel in range(2):
        ir = noise(rng, t, 180, 3700) * np.exp(-6*t/seconds) * ramp((t-.025)/.09)
        ir /= np.sqrt(ir @ ir)
        for delay, level in [(0.019, .46), (.047, -.35), (.081, .28), (.143, .22)]:
            ir[round(RATE * (delay + rng.uniform(-.006, .006)))] += level
        out[:, channel] += send * signal.fftconvolve(source, ir)[:len(dry)]
    return out


def pressure(t, floor, fall):
    # Fast pitch drop for the front, then a much slower descent. The asymmetric
    # drive and additional partials keep the pitch perceptible on a small speaker.
    p = phase(floor + 23*np.exp(-t/fall) + 104*np.exp(-t/.019))
    partials = np.sin(p) + .40*np.sin(2*p-.5) + .29*np.sin(3*p) + .16*np.sin(4*p)
    return np.tanh(1.45 * partials)


def discharge():
    rng = np.random.default_rng(SEED + 1)
    t = timebase(3.6)
    core = pressure(t, 39, .24) * np.exp(-t/.68)
    slam = .52*noise(rng, t, 115, 780)*np.exp(-t/.145)
    snap = .40*noise(rng, t, 980, 9500)*np.exp(-t/.027)
    tail = .23*noise(rng, t, 34, 126)*np.exp(-t/1.13)
    x = pan(core + slam + snap + tail)
    # Preserve the lightdrive's descending chirp without doubling its sub.
    add(x, 0, pan(.52*band(clip('lightdrive_jump'), 105, 6200)))
    add(x, .036, pan(.24*band(clip('rv_release'), 160, 5200), -.35))
    for side in (-1, 1):
        arc = noise(rng, t, 420, 3400) * np.exp(-t/.38)
        add(x, .012 if side < 0 else .023, pan(.14*arc, side*.85))
    return reflections(rng, np.tanh(x), 1.7, .26) * edges(t, .0007, .35)[:, None]


def rupture():
    rng = np.random.default_rng(SEED + 2)
    t = timebase(5.8)
    # Stagger the pressure front, pulverised rock and slower rolling aftershock.
    front = pressure(t, 34, .46) * np.exp(-t/.97)
    x = pan(front + .62*noise(rng, t, 310, 6200)*np.exp(-t/.079))
    for offset, low, high, decay, gain, side in [
            (.008, 75, 440, .53, .55, 0), (.065, 230, 1850, .64, .30, -.63),
            (.115, 170, 2300, .71, .28, .69), (.29, 30, 105, 1.74, .41, 0),
            (.63, 65, 330, 1.21, .23, .26), (1.27, 36, 160, 1.12, .18, -.32)]:
        roll = noise(rng, t, low, high) * np.exp(-t/decay) * ramp(t/(.005+offset*.13))
        add(x, offset, pan(gain * roll, side))
    return reflections(rng, np.tanh(x), 2.4, .34) * edges(t, .0005, .6)[:, None]


def rubble(seconds, seed):
    """Travelling fractures with clustered splinters and much shorter bright grains."""
    rng = np.random.default_rng(seed)
    t = timebase(seconds)
    x = pan(.087*noise(rng, t, 45, 185))
    for at in np.sort(rng.uniform(0, seconds, round(5*seconds))):
        side = rng.uniform(-.86, .86)
        size = rng.uniform(.58, 1.55)
        s = timebase(.48*size)
        # Each slab has a different set of damped, inharmonic modes.
        modes = sum(np.sin(TAU*f*s/size) for f in rng.uniform(110, 670, 5))
        body = (.16*modes + .31*noise(rng, s, 84, 750)) * np.exp(-s/(.09*size))
        tear = .45*noise(rng, s, 520, 5100) * np.exp(-s/(.018*size))
        add(x, at, pan((body+tear)*ramp(s/.0006), side))
        for _ in range(rng.integers(8, 23)):
            delay = rng.exponential(.061)
            s = timebase(rng.uniform(.014, .093))
            splinter = noise(rng, s, 370, rng.uniform(1400, 7600))
            splinter *= np.exp(-5*s/s[-1]) * ramp(s/.00035)
            add(x, at+delay, pan(rng.uniform(.09, .34)*splinter,
                                 np.clip(side + rng.normal(0, .23), -.98, .98)))
    for _ in range(round(103*seconds)):
        s = timebase(rng.uniform(.005, .042))
        tick = np.sin(TAU*rng.uniform(2300, 10500)*s) + .74*rng.standard_normal(len(s))
        tick *= np.exp(-6*s/s[-1]) * ramp(s/.00017)
        add(x, rng.uniform(0, seconds), pan(rng.uniform(.025, .147)*tick, rng.uniform(-1, 1)))
    return reflections(rng, np.tanh(1.38*x), 1.28, .19) * edges(t, .003, .16)[:, None]


def opening(rng, charge, fire):
    t = timebase(fire)
    x = pan(.017*np.sin(TAU*53*t) + .013*noise(rng, t, 65, 250))
    for side in (-1, 1):
        x += pan(.005*noise(rng, t, 280, 1080), side)
    s = timebase(fire-charge)
    u = s/(fire-charge)
    # Varispeed the first 2.35 s, leaving out the piercing top of the sweep.
    coil = signal.resample(clip('lightdrive_charge')[:round(2.35*RATE)], len(s))
    p = phase(57 + 109*u**2)
    current = np.sin(p) + .43*np.sin(2.01*p) + .17*np.sin(4.03*p)
    rise = .26*band(coil, 45, 1800) + .093*current + .055*u*noise(rng, s, 190, 1900)
    add(x, charge, pan(rise * (.28+.72*u) * edges(s, .13, .092)))
    return reflections(rng, x, 1.1, .22) * edges(t, .31, .048)[:, None]


def crossing(rng, seconds):
    t = timebase(seconds)
    u = t/seconds
    p = phase(85 + 68*np.exp(-t/.65) + 97*u**5 + 2*np.sin(9*t))
    flux = .084*np.tanh(np.sin(p) + .47*np.sin(3.006*p))
    flux += .038*noise(rng, t, 150, 980) * (1 + .36*np.sin(2.03*p))
    x = pan(flux, -.4 + .76*u)
    # Rush past the camera as the view cuts down the barrel, then build to contact.
    flyby = np.exp(-((t-1.5)/.41)**2)
    for side in (-1, 1):
        x += pan(noise(rng, t, 320, 3400)*(.009+.048*flyby+.045*u**8), side)
    x += pan(.082*noise(rng, t, 39, 136)*(.47+flyby+u**4))
    return x * edges(t, .18, .10)[:, None]


def station_view(rng, seconds, split, boom):
    t = timebase(seconds)
    x = pan(.101*noise(rng, t, 30, 75) + .028*noise(rng, t, 103, 220))
    # Close mic drops out entirely. A few hull resonances carry distant impacts.
    add(x, 0, .23*boom[round(1.65*RATE):])
    x += .24*rubble(seconds, SEED+5)
    for frac, gain in [(.18, .63), (.41, .48), (.58, .58), (.69, .37), (.84, .30)]:
        at = split + frac*(seconds-split)
        s = timebase(1.6)
        thump = pressure(s, rng.uniform(37, 51), .23)*np.exp(-s/.34)
        shiver = noise(rng, s, 110, 790)*np.exp(-s/.28)
        add(x, at, pan(gain*(.61*thump + .38*shiver)*ramp(s/.007), .19))
    x = signal.sosfilt(signal.butter(3, 640, fs=RATE, output='sos'), x, axis=0)
    return x * edges(t, .006, .11)[:, None]


def orbit(rng, seconds, settle):
    t = timebase(seconds)
    u = np.minimum(1, t/settle)
    drift = np.sin(np.pi*u)**2
    x = pan((.071-.044*u)*np.sin(TAU*46*t) + .024*np.sin(TAU*92.13*t))
    x += pan((.054-.045*u)*noise(rng, t, 34, 158))
    for side in (-1, 1):
        ring = np.sin(TAU*(369.1 + side*.37)*t + .24*np.sin(1.7*t))
        ring += .39*np.sin(TAU*(554.6+side*.53)*t)
        dust = noise(rng, t, 610, 3760)
        x += pan((.006+.012*drift)*ring + (.002+.012*drift)*dust, side)
    for i in range(3):
        s = timebase(.52*settle)
        sweep = noise(rng, s, 220, 1260) * np.sin(np.pi*s/s[-1])**3
        add(x, i*.19*settle, pan(.027*sweep, (-1)**i*np.cos(np.pi*s/s[-1])))
    return reflections(rng, x, 2.6, .38) * edges(t, .10, .63)[:, None]


def master(x, peak_db):
    # Linked lookahead limiter. Hold the largest peak through the smoothing
    # window so that neither channel can overshoot when the gain changes.
    x = np.tanh(1.06 * band(x, 24, 16400))
    radius = round(.006 * RATE)
    peak = ndimage.maximum_filter1d(np.abs(x).max(axis=1), 2*radius+1)
    ceiling = 10**(peak_db/20)
    gain = ceiling / np.maximum(peak, ceiling)
    gain = ndimage.uniform_filter1d(gain, 2*radius+1)
    return x * gain[:, None]


def render(frames, thud, boom, debris):
    rng = np.random.default_rng(SEED)
    charge, fire, impact, flash, station, splits, wide, hold, end = (
        frame / FPS for frame in frames)
    near = np.zeros((round(station * RATE), 2))
    add(near, 0, opening(rng, charge, fire))
    add(near, fire, thud)
    add(near, fire, crossing(rng, impact-fire))
    add(near, impact, .66*signal.resample_poly(boom, 7, 10, axis=0))
    fault = rubble(flash-impact, SEED+4)
    fault *= np.linspace(.25, .94, len(fault))[:, None]
    add(near, impact, fault)
    # Pull down the fault network just before the flash to expose the attack.
    n = round(.09*RATE)
    stop = round(flash * RATE)
    near[stop-n:stop] *= np.linspace(1, .08, n)[:, None]
    add(near, flash, 1.08*boom)
    add(near, flash, .85*debris)
    cut_fade = round(.008 * RATE)
    near[-cut_fade:] *= np.linspace(1, 0, cut_fade)[:, None]
    far = station_view(rng, wide-station, splits-station, boom)
    ring = orbit(rng, end-wide, hold-wide)
    mix = np.concatenate((near, far, ring))
    assert len(mix) == frames[-1] * SAMPLES_PER_FRAME
    return master(mix, MIX_PEAK_DB)


def write(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    if not np.isfinite(data).all() or np.max(np.abs(data)) >= 1:
        raise ValueError(f'out-of-range PCM in {path}')
    pcm = np.rint(data * 32767).astype('<i2')
    wavfile.write(path, RATE, pcm)
    print(f'{path}  {len(pcm)/RATE:.3f} s  {20*np.log10(np.max(np.abs(data))):.2f} dBFS')


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('output', type=Path)
    parser.add_argument('--write-assets', action='store_true', help='also regenerate the three game WAVs')
    for name, frame in [('charge', CHARGE), ('fire', FIRE), ('impact', IMPACT), ('flash', None),
                        ('station', STATION), ('splits', SPLITS), ('wide', WIDE), ('hold', HOLD), ('end', END)]:
        parser.add_argument('--'+name, type=int, default=frame, metavar='FRAME')
    args = parser.parse_args()
    if args.flash is None:
        args.flash = args.impact + FUSE
    cues = (args.charge, args.fire, args.impact, args.flash, args.station,
            args.splits, args.wide, args.hold, args.end)
    if args.charge < 0 or any(a >= b for a, b in zip(cues, cues[1:])):
        parser.error('expected 0 <= charge < fire < impact < flash < station < splits < wide < hold < end')
    thud, boom, debris = discharge(), rupture(), rubble(4.2, SEED+3)
    if args.write_assets:
        for name, x in [('railgun_thud', thud), ('mun_rupture', boom), ('mun_crackle', debris)]:
            write(SOUNDS / f'bdnukes_{name}.wav', master(x, ASSET_PEAK_DB))
    write(args.output, render(cues, thud, boom, debris))


if __name__ == '__main__':
    main()
