---
language:
- zh
- en
license: apache-2.0
library_name: gguf
pipeline_tag: text-generation
base_model: LorisYounger/ChatVPet-qw4-96e-v2
base_model_relation: quantized
tags:
- conversational
- vpet
- llama.cpp
- qwen4exp
---

# ChatVPet-qw4-96e-v2-GGUF

[English](README_en.md)

这是《虚拟桌宠模拟器》萝莉斯 v2 对话模型的 GGUF 量化版，用来在本地通过 llama.cpp 或 LM Studio 跑桌宠聊天。

三个量化文件都来自同一份 [BF16 原模型](https://huggingface.co/LorisYounger/ChatVPet-qw4-96e-v2)。v2 一方面把整套训练集重新整理优化过一遍（补全历史聊天、日记、前情提要、引用和工具回执，按真实 `ChatVPet.ChatProcess` 逻辑构造长对话，并专门补强了活动启停切换、屏幕观察与点击互动），另一方面把底座升级为剪枝后的 `Qwen4-35B-A3B`（96 专家 / 每次激活 8 个 / 40 层），兼顾对话质量与生成速度。模型以简体中文为主，同时也支持繁体中文和英文对话（英文目前支持得还不够彻底，偶尔可能蹦出几个中文字）。

主文件只含文字权重，可以独立运行；如果想省掉一轮外部视觉模型、让 ChatVPet 自己直接看图，也可以按需再下载一份共用的 `mmproj` 视觉投影文件。

下好对应档位的 `.gguf` 文件和 [system_prompt.txt](./system_prompt.txt) 就能直接用。

## 选哪个量化版本

先看显存大小：

- **16 GB 及以上显存**：直接选 [Q6_K（31.70 GiB）](./ChatVPet-qw4-96e-v2-Q6_K.gguf)。跟原版 BF16 几乎没差，749 题只差 1 题，验证 loss 只多了 `+0.00176`。
- **12 GB 显存**：默认选 [Q5_K_M（24.25 GiB）](./ChatVPet-qw4-96e-v2-Q5_K_M.gguf)。8K 上下文实测占 11.04 GiB 显存，刚好能把全部计算层放进显卡，文件比 Q6_K 省 7.45 GiB，长对话和工具路由都保持在高位。
- **10–12 GB 显存紧张 / 想开更大上下文**：选 [Q4_K_M（21.65 GiB）](./ChatVPet-qw4-96e-v2-Q4_K_M.gguf)。显存压到 9.70 GiB、速度最快，日常闲聊没问题，但在截屏和查日记这类工具判断上会比 Q5_K_M / Q6_K 明显多错一些。

**为什么文件有 22–32 GB，显存却只要 10–13 GB？**  
Qwen4 这个架构里有一张很大的每层词嵌入表（`per_layer_token_embd`，按档位占 13.1–20.3 GiB）。它只做查表，不吃算力，启动时把它放到内存（`-ot 'per_layer_token_embd=CPU'`），剩下全部 40 层塞进 GPU（`-ngl 99`）就能满速跑。内存方面建议机器有 24–32 GB 以上。

### 实测对比（RTX 5090 D，`-ngl 99 -ot 'per_layer_token_embd=CPU' -c 8192`）

| 版本 | 文件大小 | 实测显存 (c=8192) | 生成速度 (tg128) | 验证 loss ↓ (ΔBF16) | 桌宠回归总通过 | 核心路由 (/464) | 长对话 L0–L6 (/140) | 专项长文 (/145) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| [Q6_K](./ChatVPet-qw4-96e-v2-Q6_K.gguf) | 31.70 GiB | 12,770 MiB (12.47 GiB) | 172.3 t/s | 1.66893 (+0.00176) | 709/749 | 441/464 | 136/140 | 132/145 |
| [Q5_K_M](./ChatVPet-qw4-96e-v2-Q5_K_M.gguf) | 24.25 GiB | 11,308 MiB (11.04 GiB) | 148.0 t/s | 1.67466 (+0.00749) | 699/749 | 435/464 | 135/140 | 129/145 |
| [Q4_K_M](./ChatVPet-qw4-96e-v2-Q4_K_M.gguf) | 21.65 GiB | 9,934 MiB (9.70 GiB) | 185.5 t/s | 1.69089 (+0.02371) | 682/749 | 425/464 | 132/140 | 125/145 |
| HF-BF16（原模型） | 66.8 GiB | — | — | 1.66717 (0.00000) | 710/749 | 443/464 | 138/140 | 129/145 |

几点补充差异：

- **Q6_K**：749 题里有 49.0% 的回答和 BF16 一字不差，核心截屏路由 `18/20`、查日记 `16/16`。
- **Q5_K_M**：长对话 L0–L6 拿到 `135/140`，已知答案时 `0/56` 乱查日记，464 道核心题 `0` 截断。
- **Q4_K_M**：80 题风格抽检 `80/80` 通过协议校验且无截断，但核心截屏路由掉到 `10/20`、查日记掉到 `11/16`，压缩长对话里偶发漏发截屏请求、直接猜画面。

验证 loss 在固定的 1,462 条验证对话（含 484 条多轮对话、36,710 个回复 token）上统计，只算萝莉斯回复部分，带 95% paired bootstrap 区间（见 [loss-report.json](./loss-report.json)）。回归测试在 `temperature=0`、`max_new_tokens=160` 下跑完 749 题，并过了一遍真实的 C# `ChatProtocol.TryParse` 校验（逐组数据见 [evaluation.json](./evaluation.json)）。

## 怎么跑起来

需要支持 `qwen4exp` 架构的新版 llama.cpp 或 LM Studio。在模型目录下用 `llama-server` 启动本地接口：

```sh
llama-server -m ChatVPet-qw4-96e-v2-Q5_K_M.gguf \
  --alias chatvpet --host 127.0.0.1 --port 8080 \
  -ngl 99 -ot 'per_layer_token_embd=CPU' -np 1 -c 8192 \
  --jinja --reasoning off --repeat-penalty 1.08
```

显存 16 GB 以上把文件名换成 `ChatVPet-qw4-96e-v2-Q6_K.gguf` 即可。如果用纯 CPU 跑 `Q4_K_M` 遇到指令集重排崩溃，命令末尾加一个 `-nr`（`--no-repack`）。

调用 `/v1/chat/completions` 时，把 `system_prompt.txt` 填到第一条 `system` 消息里，模板直接用模型自带的 Jinja 模板。

- **日常聊天推荐参数**：`temperature=0.7`、`top_p=0.9`、`repeat_penalty=1.08`（或 `frequency_penalty=0.2`）、`max_tokens=512`（能避免极少数长回答出现复读）。
- **复现上表测试分数**：`temperature=0`、`max_tokens=160`。

在 RTX 5090 D 上，`-ngl 99 -ot 'per_layer_token_embd=CPU' -c 8192` 下各档实测资源占用与吞吐：

- **Q6_K**：显存 `12,770 MiB`（权重 `11,296 MiB` + KV/缓冲），内存 mmap 表 `20.27 GiB`，`pp512` `4983 t/s`，`tg128` `172.3 t/s`
- **Q5_K_M**：显存 `11,308 MiB`（权重 `9,835 MiB` + KV/缓冲），内存 mmap 表 `14.31 GiB`，`pp512` `5417 t/s`，`tg128` `148.0 t/s`
- **Q4_K_M**：显存 `9,934 MiB`（权重 `8,460 MiB` + KV/缓冲），内存 mmap 表 `13.11 GiB`，`pp512` `5008 t/s`，`tg128` `185.5 t/s`

实测回复示例（玩家说“别学习了，陪我打游戏吧”，`Q5_K_M` 输出）：

```text
[delegate][expression:cheerful]
好呀，我先把学习停下，这就切到游戏界面。
```

第一行标签由桌宠解析，用来切表情或触发宿主操作（`[delegate]`、`[recall]`、`[screenshot]`、`[animation]`、`[quit]`），第二行开始才是气泡里显示给玩家的话。

## 可选：让 ChatVPet 自己看图

默认走纯文字版能省下约 1.2 GiB 显存，看图交给宿主侧视觉模型转文字再喂给萝莉斯。如果你想省掉一轮单独的视觉模型调用、直接把截图发给 ChatVPet，可以额外下载三档共用的 [视觉投影（858 MiB）](./mmproj-ChatVPet-qw4-96e-v2-F16.gguf)，并在上面的启动命令末尾加上：

```sh
--mmproj mmproj-ChatVPet-qw4-96e-v2-F16.gguf
```

在 RTX 5090 D 上实测 `Q5_K_M`（`-c 8192`）：纯文字占 `11,308 MiB` 显存，额外把 `mmproj` 放到 GPU 后峰值显存升至 `12,534 MiB`（多占 `1,226 MiB`）；如果是 12 GB 显卡，再补一个 `--no-mmproj-offload` 把视觉编码器放到 CPU 上跑，显存会回落到 `11,318 MiB`，几乎不挤占主模型显存。在测试图上，三个量化档搭配这份 `mmproj` 都能直接读出中间的数字 731、左边的红色方块和右边的蓝色圆球，并按桌宠协议回复。

## 接入桌宠与注意事项

- 在 ChatVPet 插件设置里勾选“使用 ChatVPet 专用提示词”，使用与本目录 [system_prompt.txt](./system_prompt.txt) 一致的提示词即可。处理库与插件见 [LorisYounger/ChatVPet](https://github.com/LorisYounger/ChatVPet)。
- 查价、购买、喂食等游戏操作仍建议配一个独立的通用模型负责工具调用，ChatVPet 只管对白和发标签；看图则可按显存情况选择外部视觉模型或加载上面的 `mmproj`。
- 萝莉斯犯错也是很正常的嘛（偶尔算错账，英文聊天偶发带出几个中文字，48 题约 5–6 题）。
- 下载完成后可运行 `sha256sum -c SHA256SUMS` 核对完整性，详见 [SHA256SUMS](./SHA256SUMS) · [Apache 2.0](./LICENSE)。
