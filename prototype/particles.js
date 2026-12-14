// 轻量原生 Canvas 失重粒子场（灵感源自 Antigravity 官网：纯白底、微光谱点粒、鼠标轻柔排斥流转）
// 零外部依赖，完全支持离线内网运行，并自动响应 prefers-reduced-motion

const COLORS = [
  "#4285F4", // Cobalt Blue
  "#7C5CFF", // Electric Violet
  "#0EA5E9", // Sky Cyan
  "#10B981", // Mint Green
  "#F59E0B", // Warm Amber
  "#EC4899", // Coral Rose
  "#94A3B8", // Cool Silver
  "#CBD5E1", // Mist Gray
];

export function mountParticleField(canvas, options = {}) {
  if (!canvas) return () => {};
  const ctx = canvas.getContext("2d");
  if (!ctx) return () => {};

  const {
    density = 1,
    maxAlpha = 0.72,
    interactive = true,
    ringHalo = false,
  } = options;

  const reducedMotion = window.matchMedia?.("(prefers-reduced-motion: reduce)").matches;
  let width = 0;
  let height = 0;
  let dpr = Math.min(window.devicePixelRatio || 1, 2);
  let particles = [];
  let rafId = 0;
  let pointer = { x: -9999, y: -9999, active: false };

  function resize() {
    const rect = canvas.getBoundingClientRect();
    width = Math.max(1, Math.floor(rect.width));
    height = Math.max(1, Math.floor(rect.height));
    dpr = Math.min(window.devicePixelRatio || 1, 2);
    canvas.width = Math.floor(width * dpr);
    canvas.height = Math.floor(height * dpr);
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

    const targetCount = Math.min(115, Math.max(28, Math.floor(((width * height) / 15500) * density)));
    particles = Array.from({ length: targetCount }, (_, i) => spawnParticle(i, targetCount));
  }

  function spawnParticle(index, total) {
    // 若开启 ringHalo（用于登录页），部分粒子环绕中心形成若隐若现的轨道星云感
    let x = Math.random() * width;
    let y = Math.random() * height;
    if (ringHalo && index < total * 0.55) {
      const angle = (index / (total * 0.55)) * Math.PI * 2 + (Math.random() - 0.5) * 0.4;
      const baseRadius = Math.min(width, height) * (0.28 + Math.random() * 0.24);
      x = width * 0.5 + Math.cos(angle) * baseRadius * 1.18;
      y = height * 0.5 + Math.sin(angle) * baseRadius * 0.88;
    }
    const radius = 1.4 + Math.random() * 2.4;
    const isAccent = Math.random() < 0.62;
    const color = isAccent
      ? COLORS[Math.floor(Math.random() * 6)]
      : COLORS[6 + Math.floor(Math.random() * 2)];
    return {
      x,
      y,
      homeX: x,
      homeY: y,
      vx: (Math.random() - 0.5) * 0.22,
      vy: -(0.08 + Math.random() * 0.22), // 轻盈向上的失重漂浮
      r: radius,
      color,
      alpha: (0.25 + Math.random() * 0.75) * maxAlpha,
      phase: Math.random() * Math.PI * 2,
      kind: Math.random() < 0.22 ? "dash" : "dot",
      angle: Math.random() * Math.PI,
    };
  }

  function drawFrame(time) {
    ctx.clearRect(0, 0, width, height);
    const t = time * 0.001;

    for (const p of particles) {
      if (!reducedMotion) {
        p.x += p.vx + Math.sin(t * 0.8 + p.phase) * 0.12;
        p.y += p.vy;

        if (interactive && pointer.active) {
          const dx = p.x - pointer.x;
          const dy = p.y - pointer.y;
          const dist = Math.hypot(dx, dy);
          const influence = 145;
          if (dist > 0 && dist < influence) {
            const force = ((influence - dist) / influence) * 1.35;
            p.x += (dx / dist) * force;
            p.y += (dy / dist) * force;
          }
        }

        // 柔和边界循环
        if (p.y < -14) {
          p.y = height + 14;
          p.x = Math.random() * width;
        }
        if (p.x < -14) p.x = width + 14;
        if (p.x > width + 14) p.x = -14;
      }

      const pulse = 0.78 + 0.22 * Math.sin(t * 1.6 + p.phase);
      ctx.save();
      ctx.globalAlpha = p.alpha * pulse;
      ctx.fillStyle = p.color;

      if (p.kind === "dash") {
        ctx.translate(p.x, p.y);
        ctx.rotate(p.angle + (reducedMotion ? 0 : t * 0.15));
        const w = p.r * 2.9;
        const h = Math.max(1.6, p.r * 0.85);
        ctx.beginPath();
        ctx.roundRect(-w / 2, -h / 2, w, h, h / 2);
        ctx.fill();
      } else {
        ctx.beginPath();
        ctx.arc(p.x, p.y, p.r, 0, Math.PI * 2);
        ctx.fill();
      }
      ctx.restore();
    }

    if (!reducedMotion) {
      rafId = requestAnimationFrame(drawFrame);
    }
  }

  function onPointerMove(e) {
    const rect = canvas.getBoundingClientRect();
    pointer.x = e.clientX - rect.left;
    pointer.y = e.clientY - rect.top;
    pointer.active =
      pointer.x >= 0 && pointer.x <= rect.width && pointer.y >= 0 && pointer.y <= rect.height;
  }

  function onPointerLeave() {
    pointer.active = false;
  }

  const ro = new ResizeObserver(() => {
    resize();
    if (reducedMotion) drawFrame(0);
  });
  ro.observe(canvas);
  resize();

  if (interactive && !reducedMotion) {
    window.addEventListener("pointermove", onPointerMove, { passive: true });
    window.addEventListener("pointerleave", onPointerLeave, { passive: true });
  }

  if (reducedMotion) {
    drawFrame(0);
  } else {
    rafId = requestAnimationFrame(drawFrame);
  }

  return () => {
    cancelAnimationFrame(rafId);
    ro.disconnect();
    window.removeEventListener("pointermove", onPointerMove);
    window.removeEventListener("pointerleave", onPointerLeave);
  };
}
