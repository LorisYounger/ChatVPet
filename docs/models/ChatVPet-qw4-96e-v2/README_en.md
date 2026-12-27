# ChatVPet-qw4-96e-v2

[简体中文](README.md)

This is the v2 conversational model for Lolis in *VPet Simulator* (*虚拟桌宠模拟器*).

This repository contains the merged BF16 weights (33 Safetensors shards, ~67 GB), intended for further fine-tuning, evaluation, or custom quantization. If you just want to run VPet locally on your PC, head over to the [GGUF repository](https://huggingface.co/LorisYounger/ChatVPet-qw4-96e-v2-GGUF) and grab `Q5_K_M` or `Q6_K`.

## What Changed in v2

v2 brings two major upgrades: a rebuilt and thoroughly cleaned training dataset, and a pruned Qwen4 MoE backbone.

- **Rebuilt & optimized training dataset**:
  - Re-audited the collected player-consented dialogue pool and restored full context that was previously truncated or dropped (multi-turn history, references, diaries, rolling recaps, and host receipts), while filtering out noisy samples that drifted the character voice.
  - Built long-conversation training samples directly with the real `ChatVPet.ChatProcess` runtime logic, covering continuous chat, compressed rolling recaps, memory recall, mid-chat corrections, game events, and tool receipts.
  - Reinforced common real-world edge cases: starting/stopping/switching activities (work/study/play), requesting a fresh screenshot when the screen changes, stopping robotic parroting on click interactions, and not falsely praising manually aborted activities as finished — while keeping Lolis's natural everyday tone.
  - Validated every training sample with the real C# `ChatProtocol.TryParse` parser before training so first-line headers, expressions, and pure spoken bodies stay clean and consistent.
- **Pruned Qwen4 MoE backbone**: Pruned low-frequency experts from `Qwen/Qwen4-35B-A3B`, keeping 40 layers with 96 routed experts per layer and 8 active per token. The text backbone is ~14.9B parameters, while active compute per token is roughly 3B — noticeably faster than the dense 9B v1 model. It also carries a ~20.5B per-layer embedding table (`per_layer_token_embd`) that can sit in system RAM when running GGUF to save VRAM.
- **Languages**: Primarily Simplified Chinese, with working support for Traditional Chinese and English. English support is still being refined and may occasionally mix in a few Chinese characters.

## Benchmarks

Validation loss on the fixed dev set (1,462 dialogues including 484 multi-turn conversations, 36,710 assistant target tokens):

- Token-weighted NLL: `1.66717` (perplexity `5.29715`)
- Mean per-dialogue NLL: `1.48580` (`1.69751` on the 484 multi-turn dialogues)

Three independent regression suites (`temperature=0`, `max_new_tokens=160`, all validated with the real C# `ChatVPet.ChatProcess.ChatProtocol.TryParse`):

| Suite | Passed | Notes |
| --- | ---: | --- |
| Core VPet Regression | 443/464 (95.5%) | Casual chat, activity start/stop/switch, store queries, screenshots, recall, receipts, clicks, English |
| L0–L6 Long-Dialogue | 138/140 (98.6%) | Uncompressed (L0–L2) 60/60; compressed with recaps & diaries (L3–L6) 78/80; unnecessary `[recall]` when answer is already known: 0/56 |
| Long-Context Stress | 129/145 (89.0%) | 145 valid prompts out of 155 (excluding 10 cases where the diary was not injected); covers long-range overrides, retrieval failures, and manual activity stops |
| **Total** | **710/749 (94.8%)** | C# protocol accepted: 746/749 |

On an additional 80-dialogue style check from the old dev set, C# protocol validation passed `80/80`. Full per-group breakdowns and GGUF quantization comparisons are in [evaluation.json](./evaluation.json) and [loss-report.json](./loss-report.json).

## Known Quirks

- **Making small mistakes is just part of being Lolis** (she occasionally slips on arithmetic, or mixes a few Chinese characters into English replies — around 5 out of 48 English test cases).
- **Rare greedy repetition**: Under `temperature=0`, a handful of long factual explanations can loop. Normal chat sampling with light repetition penalty (`temperature=0.7`, `top_p=0.9`, `repeat_penalty=1.08` or `frequency_penalty=0.2`, `max_tokens=512`) avoids this cleanly.
- **Vision and in-game actions**: This repository keeps the original Qwen4 vision weights intact. You can either let the host's separate vision model describe the screen as text, or pass images directly to skip an extra vision model call (the GGUF repo provides an optional `mmproj-ChatVPet-qw4-96e-v2-F16.gguf`). For checking prices, buying items, and feeding, keeping a separate tool-calling model is still recommended while ChatVPet focuses on dialogue and intent headers.

## Usage

Load this directory with a Transformers build that supports `Qwen4MoeForConditionalGeneration`. Put [system_prompt.txt](./system_prompt.txt) in the first `system` message, and pass previous user messages along with Lolis's full tagged replies across turns.

Example reply (player asks Lolis to stop studying and switch to playing a game):

```text
[delegate][expression:cheerful]
好呀，我先把学习停下，这就切到游戏界面。
```

When connecting from *VPet Simulator*, enable **"Use ChatVPet Dedicated Prompt"** in the plugin settings. See [LorisYounger/ChatVPet](https://github.com/LorisYounger/ChatVPet) for the C# processing library and plugin source code.

## Data & License

- **Training data**: Built from player-consented dialogue logs and project-generated protocol samples; not redistributed publicly. See [TrainingProtocol.md](https://github.com/LorisYounger/ChatVPet/blob/main/TrainingProtocol.md).
- **License**: Fine-tuned from Qwen4 and released under [Apache 2.0](./LICENSE).
