using System.Text;

namespace FamilyPC;

// Loopback demos have no path to a Windows desktop or its sharing pipe.
internal sealed class DemoDisplay : ILiveSource
{
    private readonly long started = Environment.TickCount64;
    public Task<byte[]> Next(byte quality, CancellationToken token)
    {
        var ms = Environment.TickCount64 - started;
        if (ms < 900) return Task.FromResult(Array.Empty<byte>());
        var seconds = ms / 1000;
        var cursor = 720 + (int)(130 * Math.Sin(ms / 1400.0));
        var progress = 45 + (int)(seconds % 60);
        var sample = $"""
        <svg xmlns="http://www.w3.org/2000/svg" width="1200" height="720" viewBox="0 0 1200 720">
        <rect width="1200" height="720" fill="#edf2fe"/>
        <path fill="#283753" d="M0 0H1200V58H0Z M0 662H1200V720H0Z"/>
        <g font-family="Segoe UI,Arial,sans-serif" fill="#253759">
          <g fill="#fff" font-size="22"><text x="32" y="37">Practice room   /   Fractions</text>
          <text x="938" y="37">Fictional desktop</text><text x="1000" y="699">15:{14 + seconds/60:00}:{seconds%60:00}</text></g>
          <rect x="340" y="67" width="520" height="48" rx="12" fill="#13413d"/>
          <text x="365" y="99" fill="#fff" font-size="24">Sharing with a parent</text>
          <text x="665" y="99" font-weight="bold" fill="#ffdb95" font-size="23">Stop sharing</text>
          <rect x="106" y="141" width="988" height="476" rx="26" fill="white"/>
          <text x="160" y="203" font-size="24" fill="#4f6594">MATH PRACTICE     ·     QUESTION 4 OF 8</text>
          <rect x="780" y="183" width="252" height="14" rx="7" fill="#e0e6ff"/>
          <rect x="780" y="183" width="{progress+45}" height="14" rx="7" fill="#5070cc"/>
          <text x="160" y="284" font-size="44" font-weight="bold">What fraction is shaded?</text>
          <g transform="translate(160 330)" fill="#5785db" stroke="#264477" stroke-width="3">
            <rect width="200" height="90" rx="10"/><rect x="220" width="200" height="90" rx="10"/>
            <rect x="440" width="200" height="90" rx="10"/><rect x="660" width="200" height="90" rx="10" fill="#f5f9ff"/>
          </g>
          <g font-size="38" text-anchor="middle">
            <rect x="160" y="475" width="260" height="88" rx="15" fill="#edf2fe"/>
            <rect x="460" y="475" width="260" height="88" rx="15" fill="#fff2d2"/>
            <rect x="760" y="475" width="260" height="88" rx="15" fill="#edf2fe"/>
            <text x="290" y="532">1 / 4</text><text x="590" y="532">3 / 4</text><text x="890" y="532">1 / 2</text>
          </g>
          <path transform="translate({cursor} 530)" d="m0 0 34 24-15 2 7 16-8 3-7-16-11 10Z" fill="#182535" stroke="#fff" stroke-width="2"/>
          <g fill="#94b2ff"><rect x="538" y="677" width="29" height="29" rx="5"/><circle cx="602" cy="691" r="15"/><rect x="636" y="677" width="29" height="29" rx="5" fill="#ffdb95"/></g>
        </g></svg>
        """;
        return Task.FromResult(Encoding.UTF8.GetBytes(sample));
    }
    public void Dispose() { }
}
