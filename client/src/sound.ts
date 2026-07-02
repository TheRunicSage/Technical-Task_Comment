let ctx: AudioContext | null = null

export function playDing(): void {
  try {
    ctx ??= new AudioContext()
    if (ctx.state === 'suspended') void ctx.resume()
    // browsers block audio until the visitor has interacted — the toast still shows
    if (ctx.state !== 'running') return
    const t = ctx.currentTime
    for (const [freq, start] of [
      [880, 0],
      [1320, 0.09],
    ] as const) {
      const osc = ctx.createOscillator()
      const gain = ctx.createGain()
      osc.frequency.value = freq
      gain.gain.setValueAtTime(0.0001, t + start)
      gain.gain.exponentialRampToValueAtTime(0.06, t + start + 0.02)
      gain.gain.exponentialRampToValueAtTime(0.0001, t + start + 0.25)
      osc.connect(gain).connect(ctx.destination)
      osc.start(t + start)
      osc.stop(t + start + 0.3)
    }
  } catch {
    // no audio on this browser — fine
  }
}
