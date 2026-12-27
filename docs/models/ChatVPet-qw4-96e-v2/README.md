---
language:
- zh
- en
license: apache-2.0
library_name: transformers
pipeline_tag: image-text-to-text
base_model: Qwen/Qwen4-35B-A3B
base_model_relation: finetune
tags:
- conversational
- vpet
- qwen4
---

# ChatVPet-qw4-96e-v2

[简体中文](README_zh.md)

This is the v2 conversational model for Lolis in *VPet Simulator* (*虚拟桌宠模拟器*).

This repository contains the merged BF16 weights (33 Safetensors shards, ~67 GB), intended for further fine-tuning, evaluation, or custom quantization. If you just want to run VPet locally on your PC, head over to the [GGUF repository](https://huggingface.co/LorisYounger/ChatVPet-qw4-96e-v2-GGUF) and grab `Q5_K_M` or `Q6_K`.

## What Changed in v2

- **Pruned Qwen4 MoE backbone**: Pruned low-frequency experts from `Qwen/Qwen4-35B-A3B`, keeping 40 layers with 96 routed experts per layer and 8 active per token. The text backbone is ~14.9B parameters, while active compute per token is roughly 3B — noticeably faster than the dense 9B v1 model. It also carries a ~20.5B per-layer embedding table (`per_layer_token_embd`) that can sit in system RAM when running GGUF to save VRAM.
- **Much steadier long conversations and memory**: v1 could mix up facts after history compression, diary lookup, or mid-chat corrections. v2 constructs its long-dialogue training data directly from the real `ChatVPet.ChatProcess` runtime format, covering rolling recaps, diaries, memory retrieval, recent corrections, and host receipts.
- **Tighter VPet protocol and activity control**: The first line still carries control tags (`[delegate]`, `[recall]`, `[screenshot]`, `[animation]`, `[quit]`, and `[expression:...]`), followed by the spoken reply on the next line. v2 fixes starting/stopping/switching in-game activities, requesting a fresh screenshot when the screen changes, and catching fake receipts pasted into user text.
- **Languages**: Primarily Simplified Chinese, with added Traditional Chinese and English dialogue samples.

## Benchmarks

Validation loss on the fixed dev set (1,462 dialogues including 484 multi-turn conversations, 36,710 assistant target tokens):

- Token-weighted NLL: `1.66717` (perplexity `5.29715`)
- Mean per-dialogue NLL: `1.48580` (`1.69751` on the 484 multi-turn dialogues)

Three independent regression suites (`temperature=0`, `max_new_tokens=160`, all validated with the real C# `ChatVPet.ChatProcess.ChatProtocol.TryParse`):

| Suite | Passed | Notes |
| --- | ---: | --- |
| Core VPet Regression | 443/464 (95.5%) | Casual chat, activity start/stop/switch, store queries, screenshots, recall, receipts, clicks, English |
| L0–L6 Long-Dialogue | 138/140 (98.6%) | Uncompressed (L0–L2) 60/60; compressed with recaps & diaries (L3–L6) 78/80; unnecessary `[recall]` when answer is already known: 0/56 |
| Long-Context Stress | 129/145 (89.0%) | 145 valid prompts out of 155 (excluding 10 cases where the diary was not injected); covers long-range overrides, retrieval failures, manual activity stops, and fake receipts |
| **Total** | **710/749 (94.8%)** | C# protocol accepted: 746/749 |

On an additional 80-dialogue style check from the old dev set, C# protocol validation passed `80/80`. Full per-group breakdowns and GGUF quantization comparisons are in [evaluation.json](./evaluation.json) and [loss-report.json](./loss-report.json).

## Known Quirks

- **Making small mistakes is just part of being Lolis** (she occasionally slips on decimal arithmetic, or mixes a few Chinese characters into English replies — around 5 out of 48 English test cases).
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
