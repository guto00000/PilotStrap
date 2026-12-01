const BLACKLIST_SUBSTRINGS = [
  "Humanoid",
  "Worldstep",
  "Timestep",
  "Substep",
  "DataSender",
  "Replicator",
  "Collision",
  "Hipheight",
  "Velocity",
  "Altitude",
  "Freefall"
];

const FLAGS = [
  {
    name: "DFIntTaskSchedulerTargetFps",
    category: "PerformanceFps",
    defaultValue: "240",
    leaguesAllowed: true,
    desc: "Define o teto de FPS do agendador. Travado em <= 240 no PilotStrap Leagues; 300+ no FreeStyle."
  },
  {
    name: "DFIntMaxFrameBufferSize",
    category: "PerformanceFps",
    defaultValue: "10",
    leaguesAllowed: true,
    desc: "Tamanho máximo do buffer de quadros. Travado em 10 no PilotStrap Leagues."
  },
  {
    name: "FFlagDebugGraphicsPreferD3D11",
    category: "PerformanceFps",
    defaultValue: "True",
    leaguesAllowed: true,
    desc: "Força DirectX 11 para menor latência de entrada e frametime estável."
  },
  {
    name: "DFFlagDebugPauseVoxelizer",
    category: "PerformanceFps",
    defaultValue: "True",
    leaguesAllowed: true,
    desc: "Reduz recálculos do voxelizador de luz dinâmica para ganhar estabilidade de FPS."
  },
  {
    name: "FIntFRMMinGrassDistance",
    category: "PerformanceFps",
    defaultValue: "0",
    leaguesAllowed: true,
    desc: "Distância mínima de renderização de grama."
  },
  {
    name: "FIntFRMMaxGrassDistance",
    category: "PerformanceFps",
    defaultValue: "0",
    leaguesAllowed: true,
    desc: "Distância máxima de renderização de grama."
  },
  {
    name: "FFlagDisablePostFx",
    category: "GraphicsCinema",
    defaultValue: "True",
    leaguesAllowed: true,
    desc: "Desativa pós-processamento (bloom/blur) para clareza competitiva máxima."
  },
  {
    name: "FIntRenderShadowIntensity",
    category: "GraphicsCinema",
    defaultValue: "0",
    leaguesAllowed: true,
    desc: "Intensidade das sombras (0 = desativadas; 50 = Cinema 1; 100 = Cinema 2)."
  },
  {
    name: "FFlagRenderGPUShaderEffects",
    category: "GraphicsCinema",
    defaultValue: "True",
    leaguesAllowed: true,
    desc: "Habilita efeitos de shader na GPU para o modo Cinema."
  },
  {
    name: "DFFlagTextureQualityOverrideEnabled",
    category: "GraphicsCinema",
    defaultValue: "True",
    leaguesAllowed: true,
    desc: "Ativa o controle manual de qualidade de texturas."
  },
  {
    name: "DFIntTextureQualityOverride",
    category: "GraphicsCinema",
    defaultValue: "1",
    leaguesAllowed: true,
    desc: "Qualidade das texturas (1 = Performance, 2 = Cinema 1, 3 = Cinema 2)."
  },
  {
    name: "FIntDebugForceMSAASamples",
    category: "GraphicsCinema",
    defaultValue: "0",
    leaguesAllowed: true,
    desc: "Amostras MSAA de antialiasing (0, 2 ou 4)."
  },
  {
    name: "FFlagDebugSkyGray",
    category: "GraphicsCinema",
    defaultValue: "True",
    leaguesAllowed: false,
    desc: "Substitui o céu por cinza neutro para treinos casuais (Exclusivo FreeStyle)."
  },
  {
    name: "DFIntConnectionMTUSize",
    category: "NetworkStability",
    defaultValue: "1492",
    leaguesAllowed: true,
    desc: "Tamanho de MTU da rede. Travado estritamente em 1492 no PilotStrap Leagues."
  },
  {
    name: "DFIntCSGLevelOfDetailSwitchingDistance",
    category: "NetworkStability",
    defaultValue: "250",
    leaguesAllowed: true,
    desc: "Distância de troca de LOD para malhas CSG."
  },
  {
    name: "FFlagHandleAltEnterFullscreenManually",
    category: "Interface",
    defaultValue: "False",
    leaguesAllowed: true,
    desc: "Permite alternar tela cheia nativa com Alt+Enter."
  },
  {
    name: "DFFlagDisableDPIScale",
    category: "Interface",
    defaultValue: "True",
    leaguesAllowed: true,
    desc: "Desativa escala automática de DPI do Windows para nitidez 1:1."
  }
];

const PRESETS = {
  Performance: {
    FFlagDebugGraphicsPreferD3D11: "True",
    FFlagDisablePostFx: "True",
    FIntRenderShadowIntensity: "0",
    DFFlagDebugPauseVoxelizer: "True",
    FIntFRMMinGrassDistance: "0",
    FIntFRMMaxGrassDistance: "0",
    DFFlagTextureQualityOverrideEnabled: "True",
    DFIntTextureQualityOverride: "1",
    FIntDebugForceMSAASamples: "0",
    DFIntConnectionMTUSize: "1492"
  },
  Cinema1: {
    FFlagDebugGraphicsPreferD3D11: "True",
    FFlagDisablePostFx: "False",
    FIntRenderShadowIntensity: "50",
    DFFlagDebugPauseVoxelizer: "False",
    DFFlagTextureQualityOverrideEnabled: "True",
    DFIntTextureQualityOverride: "2",
    FIntDebugForceMSAASamples: "2",
    FIntFRMMinGrassDistance: "100",
    FIntFRMMaxGrassDistance: "300",
    DFIntConnectionMTUSize: "1492"
  },
  Cinema2: {
    FFlagDebugGraphicsPreferD3D11: "True",
    FFlagDisablePostFx: "False",
    FFlagRenderGPUShaderEffects: "True",
    FIntRenderShadowIntensity: "100",
    DFFlagTextureQualityOverrideEnabled: "True",
    DFIntTextureQualityOverride: "3",
    FIntDebugForceMSAASamples: "4",
    FIntFRMMinGrassDistance: "250",
    FIntFRMMaxGrassDistance: "600",
    DFIntConnectionMTUSize: "1492"
  }
};

let currentMode = "Leagues";
const selectedFlags = new Map(Object.entries(PRESETS.Performance));
selectedFlags.set("DFIntTaskSchedulerTargetFps", "240");
selectedFlags.set("DFIntMaxFrameBufferSize", "10");

const catalogEl = document.getElementById("flagCatalog");
const jsonOutputEl = document.getElementById("jsonOutput");
const editionBadgeEl = document.getElementById("editionBadge");
const searchInputEl = document.getElementById("searchInput");
const categoryFilterEl = document.getElementById("categoryFilter");
const copyFeedbackEl = document.getElementById("copyFeedback");

function sanitizeForCurrentMode(map) {
  const result = {};
  for (const [key, value] of map.entries()) {
    const def = FLAGS.find(f => f.name === key);
    if (currentMode === "Leagues" && def && !def.leaguesAllowed) {
      continue;
    }
    result[key] = String(value);
  }

  if (currentMode === "Leagues") {
    const rawFps = parseInt(result.DFIntTaskSchedulerTargetFps ?? "240", 10);
    result.DFIntTaskSchedulerTargetFps = String(!Number.isFinite(rawFps) || rawFps <= 0 || rawFps > 240 ? 240 : rawFps);
    result.DFIntMaxFrameBufferSize = "10";
    result.DFIntConnectionMTUSize = "1492";
  }

  return Object.keys(result)
    .sort()
    .reduce((acc, k) => {
      acc[k] = result[k];
      return acc;
    }, {});
}

function renderCatalog() {
  const query = searchInputEl.value.trim().toLowerCase();
  const cat = categoryFilterEl.value;

  const filtered = FLAGS.filter(flag => {
    if (cat !== "all" && flag.category !== cat) return false;
    if (query && !flag.name.toLowerCase().includes(query) && !flag.desc.toLowerCase().includes(query)) return false;
    return true;
  });

  catalogEl.innerHTML = "";
  for (const flag of filtered) {
    const isSelected = selectedFlags.has(flag.name);
    const currentValue = selectedFlags.get(flag.name) ?? flag.defaultValue;

    const card = document.createElement("article");
    card.className = `flag-card ${isSelected ? "selected" : ""}`;

    const badgeClass = flag.leaguesAllowed ? "badge-leagues" : "badge-freestyle";
    const badgeText = flag.leaguesAllowed ? "Permitido: Leagues" : "Exclusivo: FreeStyle";

    card.innerHTML = `
      <div class="flag-top">
        <span class="flag-name">${flag.name}</span>
        <input type="checkbox" ${isSelected ? "checked" : ""} aria-label="Selecionar ${flag.name}" />
      </div>
      <p class="flag-desc">${flag.desc}</p>
      <div class="flag-meta">
        <span class="badge ${badgeClass}">${badgeText}</span>
        <input type="text" class="val-input" value="${currentValue}" style="width:84px;text-align:right;" />
      </div>
    `;

    const checkbox = card.querySelector('input[type="checkbox"]');
    const valInput = card.querySelector(".val-input");

    checkbox.addEventListener("change", () => {
      if (checkbox.checked) {
        selectedFlags.set(flag.name, valInput.value.trim() || flag.defaultValue);
      } else {
        selectedFlags.delete(flag.name);
      }
      renderCatalog();
      renderJsonPreview();
    });

    valInput.addEventListener("input", () => {
      if (checkbox.checked) {
        selectedFlags.set(flag.name, valInput.value.trim());
        renderJsonPreview();
      }
    });

    catalogEl.appendChild(card);
  }
}

function renderJsonPreview() {
  const sanitized = sanitizeForCurrentMode(selectedFlags);
  jsonOutputEl.textContent = JSON.stringify(sanitized, null, 2);
}

document.getElementById("btnModeLeagues").addEventListener("click", (e) => {
  currentMode = "Leagues";
  e.target.classList.add("active");
  document.getElementById("btnModeFreeStyle").classList.remove("active");
  editionBadgeEl.textContent = "LEAGUES AUDITADO";
  editionBadgeEl.className = "badge badge-leagues";
  renderJsonPreview();
});

document.getElementById("btnModeFreeStyle").addEventListener("click", (e) => {
  currentMode = "FreeStyle";
  e.target.classList.add("active");
  document.getElementById("btnModeLeagues").classList.remove("active");
  editionBadgeEl.textContent = "FREESTYLE 300+ FPS";
  editionBadgeEl.className = "badge badge-freestyle";
  if (!selectedFlags.has("DFIntTaskSchedulerTargetFps") || parseInt(selectedFlags.get("DFIntTaskSchedulerTargetFps"), 10) <= 240) {
    selectedFlags.set("DFIntTaskSchedulerTargetFps", "360");
  }
  renderCatalog();
  renderJsonPreview();
});

document.querySelectorAll(".preset-btn").forEach(btn => {
  btn.addEventListener("click", () => {
    const preset = PRESETS[btn.dataset.preset];
    selectedFlags.clear();
    for (const [k, v] of Object.entries(preset)) {
      selectedFlags.set(k, v);
    }
    selectedFlags.set("DFIntTaskSchedulerTargetFps", currentMode === "Leagues" ? "240" : "360");
    selectedFlags.set("DFIntMaxFrameBufferSize", "10");
    renderCatalog();
    renderJsonPreview();
  });
});

searchInputEl.addEventListener("input", renderCatalog);
categoryFilterEl.addEventListener("change", renderCatalog);

document.getElementById("copyJsonBtn").addEventListener("click", async () => {
  await navigator.clipboard.writeText(jsonOutputEl.textContent);
  copyFeedbackEl.textContent = "ClientAppSettings.json copiado para a área de transferência.";
  setTimeout(() => { copyFeedbackEl.textContent = ""; }, 3000);
});

document.getElementById("downloadJsonBtn").addEventListener("click", () => {
  const blob = new Blob([jsonOutputEl.textContent], { type: "application/json" });
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = "ClientAppSettings.json";
  a.click();
  URL.revokeObjectURL(url);
});

document.getElementById("runAuditBtn").addEventListener("click", () => {
  const resultEl = document.getElementById("auditResult");
  try {
    const parsed = JSON.parse(document.getElementById("auditInput").value);
    const violations = [];
    for (const [k, v] of Object.entries(parsed)) {
      if (BLACKLIST_SUBSTRINGS.some(b => k.toLowerCase().includes(b.toLowerCase()))) {
        violations.push(`Blacklist: ${k}`);
      }
      if (k.toLowerCase().includes("mtusize") && String(v) !== "1492") {
        violations.push(`MTU inválido (${k}=${v}, exigido 1492)`);
      }
      if (k.toLowerCase() === "dfinttaskschedulertargetfps") {
        const fps = parseInt(String(v), 10);
        if (!Number.isFinite(fps) || fps <= 0 || fps > 240) {
          violations.push(`FPS acima/fora do limite Leagues (${v} -> será travado em 240)`);
        }
      }
      if (k.toLowerCase() === "dfintmaxframebuffersize" && String(v) !== "10") {
        violations.push(`FrameBuffer inválido (${v} -> será travado em 10)`);
      }
    }

    resultEl.innerHTML = violations.length === 0
      ? `<span style="color: var(--cyan);">Aprovado no PC Check do PilotStrap Leagues.</span>`
      : `<span style="color: var(--coral);">Violações detectadas: ${violations.join(" | ")}</span>`;
  } catch {
    resultEl.innerHTML = `<span style="color: var(--coral);">JSON inválido.</span>`;
  }
});

renderCatalog();
renderJsonPreview();
