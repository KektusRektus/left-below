"""Small synthesis kit: everything is built from noise, sines and struck resonances, no recordings.

Loops are made on a circle: every sine fits the loop a whole number of times, noise is made from a spectrum and
filters work on the circle, so there is no seam to hide.
"""
import numpy as np

SR = 44100
TAU = 2 * np.pi


class Synth:
    def __init__(self, seed):
        self.rng = np.random.default_rng(seed)

    # --- noise ---------------------------------------------------------------------------------------------
    def noise(self, seconds, shape):
        """Noise whose spectrum is shape(f) (amplitude per frequency), RMS 1, periodic over its length."""
        n = int(round(seconds * SR))
        f = np.fft.rfftfreq(n, 1 / SR)
        a = np.nan_to_num(shape(np.maximum(f, 1e-3))) * (f > 15)
        z = a * (self.rng.normal(size=f.size) + 1j * self.rng.normal(size=f.size))
        x = np.fft.irfft(z, n)
        return x / (np.sqrt(np.mean(x ** 2)) + 1e-12)

    def wander(self, seconds, hz, low=0.0, high=1.0):
        """Slow random curve between low and high, changing about hz times a second, periodic."""
        x = self.noise_raw(seconds, lambda f: np.exp(-(f / hz) ** 2))
        x = (x - x.min()) / (np.ptp(x) + 1e-12)
        return low + (high - low) * x

    def noise_raw(self, seconds, shape):
        n = int(round(seconds * SR))
        f = np.fft.rfftfreq(n, 1 / SR)
        z = shape(f) * (self.rng.normal(size=f.size) + 1j * self.rng.normal(size=f.size))
        z[0] = 0
        return np.fft.irfft(z, n)

    # --- tones ---------------------------------------------------------------------------------------------
    def hum(self, seconds, partials, wobble=0.0, wobble_hz=3.0):
        """Sum of (Hz, level) sines, each moved to the nearest frequency that fits the loop. wobble: how far the pitch
        strays (fraction)."""
        n = int(round(seconds * SR))
        t = np.arange(n) / SR
        drift = np.zeros(n)
        if wobble > 0:
            w = self.noise_raw(seconds, lambda f: np.exp(-(f / wobble_hz) ** 2))
            w = w / (np.abs(w).max() + 1e-12) * wobble
            w -= w.mean()  # whole number of turns stays whole
            drift = np.cumsum(w) / SR
        out = np.zeros(n)
        for hz, level in partials:
            hz = max(1, round(hz * seconds)) / seconds
            out += level * np.sin(TAU * hz * (t + drift) + self.rng.uniform(0, TAU))
        return out

    # --- struck things -------------------------------------------------------------------------------------
    def modes(self, seconds, modes, attack=0.0005):
        """A struck body: (Hz, level, decay time to 1/e) each."""
        n = int(seconds * SR)
        t = np.arange(n) / SR
        out = np.zeros(n)
        for hz, level, tau in modes:
            if hz < SR * 0.45:
                out += level * np.sin(TAU * hz * t + self.rng.uniform(0, 0.6)) * np.exp(-t / tau)
        return out * np.minimum(1, t / attack)

    def plate(self, base, count, spread, tau, tilt=1.0):
        """Random modes of a metal thing: count of them from base up to base*spread Hz."""
        hz = base * spread ** np.sort(self.rng.uniform(0, 1, count))
        hz[0] = base
        return [(h, (base / h) ** tilt * self.rng.uniform(0.4, 1), tau * (base / h) ** 0.6 * self.rng.uniform(0.6, 1.2)) for h in hz]

    def burst(self, seconds, shape, attack, tau):
        n = int(seconds * SR)
        t = np.arange(n) / SR
        return self.noise(seconds, shape)[:n] * np.minimum(1, t / attack) * np.exp(-t / tau)


# --- spectra -----------------------------------------------------------------------------------------------------
def band(lo, hi, slope=2):
    return lambda f: 1 / np.sqrt(1 + (lo / f) ** (2 * slope)) / np.sqrt(1 + (f / hi) ** (2 * slope))


def pink(lo, hi, slope=2):
    b = band(lo, hi, slope)
    return lambda f: b(f) / np.sqrt(f)


def peak(hz, q, floor=0.0):
    return lambda f: floor + 1 / np.sqrt(1 + q * q * (f / hz - hz / f) ** 2)


# --- shaping -----------------------------------------------------------------------------------------------------
def env(n, points):
    """Straight lines through (seconds, level)."""
    t = np.arange(n) / SR
    return np.interp(t, [p[0] for p in points], [p[1] for p in points])


def ring_filter(x, shape):
    """Filters on the circle (loops) with an amplitude response."""
    f = np.maximum(np.fft.rfftfreq(len(x), 1 / SR), 1e-3)
    return np.fft.irfft(np.fft.rfft(x) * shape(f), len(x))


def shot_filter(x, shape):
    """The same for a one-off: room at the end so nothing wraps round."""
    pad = np.concatenate([x, np.zeros(int(0.25 * SR))])
    return ring_filter(pad, shape)[: len(x)]


def add(out, x, at, gain=1.0, wrap=False):
    """Adds x into out at a time; wrap: what sticks out comes in again at the start (loops)."""
    i = int(at * SR)
    if wrap:
        np.add.at(out, (i + np.arange(len(x))) % len(out), gain * x)
        return out
    m = min(len(x), len(out) - i)
    if m > 0:
        out[i:i + m] += gain * x[:m]
    return out


def drive(x, amount):
    return np.tanh(amount * x) / np.tanh(amount)


def fade_out(x, seconds):
    n = min(len(x), int(seconds * SR))
    x = x.copy()
    x[-n:] *= np.linspace(1, 0, n) ** 2
    return x


def level(x, db=-1.0):
    x = x - np.mean(x)
    return x / (np.abs(x).max() + 1e-12) * 10 ** (db / 20)
