# ChatVPet-qw4-96e-v2-GGUF

[简体中文](README.md)

GGUF quantizations of the v2 Lolis conversational model for *VPet Simulator* (*虚拟桌宠模拟器*), built for running locally with llama.cpp or LM Studio.

All three quantizations come from the same merged [BF16 model](https://huggingface.co/LorisYounger/ChatVPet-qw4-96e-v2). v2 pairs a rebuilt and thoroughly cleaned training dataset (restored full context for chat history, diaries, rolling recaps, references, and host receipts, long dialogues built directly from `ChatVPet.ChatProcess`, plus reinforced activity switching, screenshot observation, and click interactions) with a pruned `Qwen4-35B-A3B` MoE backbone (96 experts / top-8 active / 40 layers) for both better dialogue quality and faster generation. It is primarily Simplified Chinese, with working support for Traditional Chinese and English (English is still being refined and may occasionally mix in a few Chinese characters).

The main `.gguf` files are text-only and run standalone. If you want ChatVPet to look at screenshots directly and skip an external vision model call, you can optionally grab the shared `mmproj` file below.

Download your chosen `.gguf` file along with [system_prompt.txt](./system_prompt.txt) to get started.

## Which Quantization Should I Pick?

Pick based on your GPU VRAM:

- **16 GB+ VRAM**: Go straight for [Q6_K (31.70 GiB)](./ChatVPet-qw4-96e-v2-Q6_K.gguf). Practically indistinguishable from BF16 — 709/749 vs 710/749 on regression, with only `+0.00176` delta loss.
- **12 GB VRAM**: Default to [Q5_K_M (24.25 GiB)](./ChatVPet-qw4-96e-v2-Q5_K_M.gguf). Uses 11.04 GiB VRAM at 8K context so all 40 compute layers fit on GPU, saves 7.45 GiB on disk vs Q6_K, and keeps long-dialogue and tool routing strong.
- **10–12 GB tight VRAM / larger context**: Use [Q4_K_M (21.65 GiB)](./ChatVPet-qw4-96e-v2-Q4_K_M.gguf). Fits under 10 GiB VRAM and generates fastest, fine for casual chat, though screenshot and recall routing drop noticeably compared to Q5_K_M and Q6_K.

**Why are the files 22–32 GB if they only need 10–13 GB of VRAM?**  
Qwen4 includes a large per-layer token embedding table (`per_layer_token_embd`, 13.1–20.3 GiB depending on quant). Because it is only a lookup table, offloading it to system RAM (`-ot 'per_layer_token_embd=CPU'`) lets all 40 transformer layers stay on GPU (`-ngl 99`) at full speed. Plan for 24–32 GB+ of system RAM.

### Benchmarks (RTX 5090 D, `-ngl 99 -ot 'per_layer_token_embd=CPU' -c 8192`)

| Quant | File Size | Measured VRAM (c=8192) | Gen Speed (tg128) | Val Loss ↓ (ΔBF16) | Total Passed | Core (/464) | Long L0–L6 (/140) | Stress (/145) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| [Q6_K](./ChatVPet-qw4-96e-v2-Q6_K.gguf) | 31.70 GiB | 12,770 MiB (12.47 GiB) | 172.3 t/s | 1.66893 (+0.00176) | 709/749 | 441/464 | 136/140 | 132/145 |
| [Q5_K_M](./ChatVPet-qw4-96e-v2-Q5_K_M.gguf) | 24.25 GiB | 11,308 MiB (11.04 GiB) | 148.0 t/s | 1.67466 (+0.00749) | 699/749 | 435/464 | 135/140 | 129/145 |
| [Q4_K_M](./ChatVPet-qw4-96e-v2-Q4_K_M.gguf) | 21.65 GiB | 9,934 MiB (9.70 GiB) | 185.5 t/s | 1.69089 (+0.02371) | 682/749 | 425/464 | 132/140 | 125/145 |
| HF-BF16 (base) | 66.8 GiB | — | — | 1.66717 (0.00000) | 710/749 | 443/464 | 138/140 | 129/145 |

A few practical notes on the differences:

- **Q6_K**: Matches BF16 character-for-character on 49.0% of the 749 prompts, hitting `18/20` on core `[screenshot]` routing and `16/16` on `[recall]`.
- **Q5_K_M**: Scores `135/140` on L0–L6 long conversations with `0/56` unnecessary recall triggers and zero truncations on the 464 core cases.
- **Q4_K_M**: Passes `80/80` C# protocol checks on the style panel with zero truncations, but core `[screenshot]` drops to `10/20`, `[recall]` to `11/16`, and compressed long chats occasionally skip a screenshot request and guess what's on screen.

Validation loss is measured on the fixed 1,462-dialogue dev set (484 multi-turn dialogues, 36,710 assistant target tokens) with 95% paired bootstrap intervals in [loss-report.json](./loss-report.json). Regression runs all 749 cases at `temperature=0`, `max_new_tokens=160` and validates every reply with the real C# `ChatProtocol.TryParse` (per-suite metrics in [evaluation.json](./evaluation.json)).

## Running Locally

Requires a llama.cpp or LM Studio build that supports the `qwen4exp` architecture. Start a local OpenAI-compatible server from the model folder:

```sh
llama-server -m ChatVPet-qw4-96e-v2-Q5_K_M.gguf \
  --alias chatvpet --host 127.0.0.1 --port 8080 \
  -ngl 99 -ot 'per_layer_token_embd=CPU' -np 1 -c 8192 \
  --jinja --reasoning off --repeat-penalty 1.08
```

On 16 GB+ GPUs, swap the filename for `ChatVPet-qw4-96e-v2-Q6_K.gguf`. If you run `Q4_K_M` purely on CPU and hit an instruction-set crash during weight repacking, append `-nr` (`--no-repack`).

When calling `/v1/chat/completions`, put the contents of `system_prompt.txt` into the first `system` message and use the embedded Jinja chat template.

- **Recommended chat settings**: `temperature=0.7`, `top_p=0.9`, `repeat_penalty=1.08` (or `frequency_penalty=0.2`), `max_tokens=512` (prevents rare repetition loops on long answers).
- **Reproducing the benchmark table**: `temperature=0`, `max_tokens=160`.

Measured memory & throughput on RTX 5090 D (`-ngl 99 -ot 'per_layer_token_embd=CPU' -c 8192`):

- **Q6_K**: `12,770 MiB` VRAM (`11,296 MiB` weights + KV/compute), `20.27 GiB` CPU mmap PLE table, `pp512` `4983 t/s`, `tg128` `172.3 t/s`
- **Q5_K_M**: `11,308 MiB` VRAM (`9,835 MiB` weights + KV/compute), `14.31 GiB` CPU mmap PLE table, `pp512` `5417 t/s`, `tg128` `148.0 t/s`
- **Q4_K_M**: `9,934 MiB` VRAM (`8,460 MiB` weights + KV/compute), `13.11 GiB` CPU mmap PLE table, `pp512` `5008 t/s`, `tg128` `185.5 t/s`

Sample output (player asks Lolis to stop studying and play a game, `Q5_K_M`):

```text
[delegate][expression:cheerful]
好呀，我先把学习停下，这就切到游戏界面。
```

The first line holds control tags parsed by VPet (`[delegate]`, `[recall]`, `[screenshot]`, `[animation]`, `[quit]`, `[expression:...]`); the second line onward is shown in the speech bubble.

## Optional: Direct Vision Input (`mmproj`)

Running text-only saves ~1.2 GiB of VRAM by letting the host's external vision model describe screenshots as text. If you'd rather send images straight to ChatVPet and skip that extra vision hop, download the shared [vision projector (858 MiB)](./mmproj-ChatVPet-qw4-96e-v2-F16.gguf) and append it to the `llama-server` command:

```sh
--mmproj mmproj-ChatVPet-qw4-96e-v2-F16.gguf
```

Measured on RTX 5090 D with `Q5_K_M` (`-c 8192`): text-only uses `11,308 MiB` VRAM, offloading `mmproj` to GPU brings peak VRAM to `12,534 MiB` (`+1,226 MiB`), and adding `--no-mmproj-offload` moves the vision encoder to CPU, bringing VRAM right back down to `11,318 MiB` so 12 GB GPUs stay comfortable. On the test image, all three quantizations paired with this `mmproj` correctly read the number `731`, the red square on the left, and the blue circle on the right while keeping the VPet protocol header.

## VPet Integration & Notes

- In the VPet plugin settings, enable **"Use ChatVPet Dedicated Prompt"** ("使用 ChatVPet 专用提示词") with [system_prompt.txt](./system_prompt.txt). Source code and integration guide: [LorisYounger/ChatVPet](https://github.com/LorisYounger/ChatVPet).
- Keeping a separate general tool-calling model for price checks, purchases, and feeding is still recommended; for screenshots you can choose either an external vision model or the optional `mmproj` above.
- Making small mistakes is just part of being Lolis (occasional arithmetic slips, or a few Chinese characters showing up in English replies — around 5–6 out of 48 English test prompts).
- Verify your downloads with `sha256sum -c SHA256SUMS` ([SHA256SUMS](./SHA256SUMS) · [Apache 2.0](./LICENSE)).
