# ChatVPet

[简体中文](README.md)

## VPet's life is only two minutes, I want to give her a full life

**ChatVPet** is a dedicated language model and chat processing framework built for *VPet Simulator* (*虚拟桌宠模拟器*). In early AI chat tests, general models without domain training were often slow, inconsistent in persona, or prone to off-character replies. We started ChatVPet to train a tailored conversational model on player-approved chat data, alongside an open-source processing library and VPet plugin.

The latest model **ChatVPet-qw4-96e-v2** (alongside the lighter **ChatVPet-qw35-9B-v1**) is available on Hugging Face in both full BF16 and local-friendly GGUF formats. The companion `ChatVPet.ChatProcess` library and `VPet.Plugin.ChatVPet` plugin separate roleplay dialogue from tool execution, with memory retrieval, diary/recap compression, and receipt-verified host actions.

## Model Downloads

### ChatVPet-qw4-96e-v2 (Recommended, Latest)

Trained on a rebuilt and thoroughly cleaned dataset (restored full context, long conversations built directly from `ChatVPet.ChatProcess`, and reinforced activity switching, screenshots, and click interactions) paired with a pruned `Qwen/Qwen4-35B-A3B` MoE backbone (40 layers, 96 routed experts per layer, 8 active per token). Primarily Simplified Chinese, with working support for Traditional Chinese and English (English replies may occasionally mix in a few Chinese characters).

| Repository | Format & Use Case | Recommended Start |
|---|---|---|
| [LorisYounger/ChatVPet-qw4-96e-v2](https://huggingface.co/LorisYounger/ChatVPet-qw4-96e-v2) | Merged BF16 weights (~67 GB across 33 Safetensors shards) for Transformers or further fine-tuning | Full repository |
| [LorisYounger/ChatVPet-qw4-96e-v2-GGUF](https://huggingface.co/LorisYounger/ChatVPet-qw4-96e-v2-GGUF) | Quantized GGUF builds for llama.cpp / LM Studio (`Q6_K`, `Q5_K_M`, `Q4_K_M`) plus optional F16 `mmproj` for vision | **Q6_K** for 16 GB+ VRAM; **Q5_K_M** for 12 GB VRAM |

Requires a llama.cpp or LM Studio build supporting `qwen4exp`. Offloading the per-layer embedding table to RAM (`-ot 'per_layer_token_embd=CPU'`) keeps all 40 compute layers on GPU so `Q5_K_M` runs in 11.04 GiB VRAM at 148 tok/s:

```sh
llama-server -m ChatVPet-qw4-96e-v2-Q5_K_M.gguf \
  --alias chatvpet --host 127.0.0.1 --port 8080 \
  -ngl 99 -ot 'per_layer_token_embd=CPU' -np 1 -c 8192 \
  --jinja --reasoning off --repeat-penalty 1.08
```

To skip an external vision model and pass images directly, also download `mmproj-ChatVPet-qw4-96e-v2-F16.gguf` (858 MiB) and append `--mmproj mmproj-ChatVPet-qw4-96e-v2-F16.gguf` (add `--no-mmproj-offload` on 12 GB GPUs).

### ChatVPet-qw35-9B-v1 (Lighter 9B Option)

If your GPU has under 10 GB VRAM or under 24 GB system RAM, the dense 9B v1 release (`Qwen/Qwen3.5-9B`) remains available:

| Repository | Format & Use Case | Recommended Start |
|---|---|---|
| [LorisYounger/ChatVPet-qw35-9B-v1](https://huggingface.co/LorisYounger/ChatVPet-qw35-9B-v1) | Merged BF16 weights (~19.3 GB across 4 Safetensors shards) | Full repository |
| [LorisYounger/ChatVPet-qw35-9B-v1-GGUF](https://huggingface.co/LorisYounger/ChatVPet-qw35-9B-v1-GGUF) | Quantized GGUF builds (`Q5_K_M`, `Q6_K`, `Q4_K_M`) plus optional F16 `mmproj` | **Q5_K_M** (6.19 GiB, text-only) |

When connecting from the VPet plugin, enable **"Use ChatVPet Dedicated Prompt"** ("使用 ChatVPet 专用提示词") in settings so the plugin renders the matching prompt template ([system-chatvpet-template.txt](training/chatvpet/system-chatvpet-template.txt)). For benchmarks, quantization comparisons, SHA-256 checksums, and vision setup, see [Release.md](Release.md) and the model cards ([v2 BF16](docs/models/ChatVPet-qw4-96e-v2/README_en.md) · [v2 GGUF](docs/models/ChatVPet-qw4-96e-v2-GGUF/README_en.md) · [v1 BF16](docs/models/ChatVPet-qw35-9B-v1/README.md) · [v1 GGUF](docs/models/ChatVPet-qw35-9B-v1-GGUF/README.md)).

## Architecture: Dialogue & Tool Separation

To keep conversation natural while ensuring reliable in-game actions (checking prices, buying items, feeding, animations), responsibilities are split across four parts:

- **ChatVPet** handles dialogue, speaking expressions, and intent headers (`[delegate]`, `[recall]`, `[screenshot]`, `[animation]`, `[quit]`).
- **ChatVPetProcess** manages per-save sessions, hybrid knowledge/memory retrieval (embedding + reranker), diary and rolling recap compression, protocol formatting, and receipt tracking.
- **ToolCallAI** (a separate tool-calling and vision-capable model, such as DeepSeek or OpenAI models) selects host tools, reads screenshots, and generates diary/recap summaries.
- **VPet Plugin** validates prices, budgets, inventory, and pet state before execution, persists host receipts to prevent duplicate purchases on retry or restart, and hands verified outcomes back to **ChatVPet** for the follow-up reply.

In simulated store and host integration tests, pairing `ChatVPet-qw35-9B-v1` (`Q5_K_M`) for dialogue with a separate tool-calling model passed **21/21** checks, compared to **9/21** when using ChatVPet for both dialogue and tool execution.

## Repository Contents

| Project / Doc | Description |
|---|---|
| [ChatVPet.ChatProcess](ChatVPet.ChatProcess) | .NET 8 chat processing library (retrieval, diaries & recaps, protocol parsing, model API client, receipt state) |
| [VPet.Plugin.ChatVPet](VPet.Plugin.ChatVPet) | .NET 8 Windows/WPF plugin integrating `ChatVPet.ChatProcess` into *VPet Simulator* |
| [ChatVPetProcess.md](ChatVPetProcess.md) | Library installation, API setup, dialogue protocol, and receipt specification (Chinese) |
| [VPet.Plugin.ChatVPet/README.md](VPet.Plugin.ChatVPet/README.md) | Plugin settings, save layout, build, and offline verification guide (Chinese) |
| [Release.md](Release.md) | Model release history and evaluation summary (Chinese) |

Open [ChatVPet.sln](ChatVPet.sln) in Visual Studio to build and develop.

## Roadmap & Milestones

- **Data Collection**: Ongoing opt-in Simplified Chinese chat data collection via [ChatGPT for Workshop Creators](https://steamcommunity.com/sharedfiles/filedetails/?id=3157090829).
- **Early Prototype (`ChatVPet_v0.11`, 2024-05-15)**: Initial ChatGLM-6B experiment on early data.
- **Framework Rewrite (2026-11)**: Rewrote `ChatVPetProcess` and the VPet plugin with separated dialogue/tool roles, memory retrieval, diary/recap compression, and receipt recovery.
- **v1 Model Release (`ChatVPet-qw35-9B-v1`, 2026-11-24)**: Published Qwen3.5-9B-based BF16 and GGUF weights on Hugging Face.
- **v2 Model Release (`ChatVPet-qw4-96e-v2`, 2026-12-27 — Current)**: Published `ChatVPet-qw4-96e-v2` (BF16, GGUF quantizations, and optional F16 `mmproj`) trained on the rebuilt dataset atop pruned Qwen4-35B-A3B (96 experts / top-8), with major improvements to long-conversation recap/diary memory and activity control.
- **Next**: Continue gathering real opt-in chats and player feedback to refine daily companionship and multilingual quality.

## Training Data & Licenses

- **Training Data**: Collected only with explicit player consent and not redistributed publicly. See [TrainingProtocol.md](TrainingProtocol.md).
- **Source Code**: Licensed under [GPL-3.0](LICENSE).
- **Model Weights**: Licensed under Apache 2.0 (provided in the Hugging Face model repositories).
