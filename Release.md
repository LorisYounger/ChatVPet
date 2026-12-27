## 模型版本

### ChatVPet-qw4-96e-v2（2026-12-27，正式版）

v2 一方面把整套训练集重新整理优化过一遍（补全玩家授权对话中的完整上下文，按 `ChatVPet.ChatProcess` 真实逻辑构造长对话，并针对活动启停切换、屏幕观察与点击互动做了清洗补强），另一方面把底座升级为剪枝后的 Qwen4-35B-A3B（40 层、每层 96 个专家、每次激活 8 个），文本主干约 14.9B、实际激活约 3B，对话速度比上一代 9B 稠密模型快不少。模型以简体中文为主，同时也支持繁体中文和英文对话（英文支持还不够彻底，偶尔可能蹦出几个中文字）。

在 749 道回归测试上（464 道核心路由 + 140 道 L0–L6 长对话 + 145 道长上下文专项，`temperature=0`），BF16 原模型通过 710/749（其中 L0–L6 长对话 138/140，已知答案时过召回 0/56）。GGUF 提供 Q6_K、Q5_K_M 和 Q4_K_M 三档主权重，并附可选 F16 视觉投影（`mmproj-ChatVPet-qw4-96e-v2-F16.gguf`，858 MiB）：启动时用 `-ot 'per_layer_token_embd=CPU'` 把词嵌入大表放到内存、其余全放 GPU，16 GB 及以上显存直接选 Q6_K（12.47 GiB 显存，709/749，几乎和 BF16 无差），12 GB 显存选 Q5_K_M（11.04 GiB 显存，699/749），显存更紧再考虑 Q4_K_M（9.70 GiB，682/749）。日常聊天建议加 `repeat_penalty=1.08`（或 `frequency_penalty=0.2`），查价、购买等游戏操作仍建议搭配独立工具模型。

模型发布至 Hugging Face：

- BF16 完整权重：[LorisYounger/ChatVPet-qw4-96e-v2](https://huggingface.co/LorisYounger/ChatVPet-qw4-96e-v2)（仓库内模型卡：[简体中文](docs/models/ChatVPet-qw4-96e-v2/README.md) · [English](docs/models/ChatVPet-qw4-96e-v2/README_en.md)）
- GGUF 量化版（推荐本地部署）：[LorisYounger/ChatVPet-qw4-96e-v2-GGUF](https://huggingface.co/LorisYounger/ChatVPet-qw4-96e-v2-GGUF)（仓库内模型卡：[简体中文](docs/models/ChatVPet-qw4-96e-v2-GGUF/README.md) · [English](docs/models/ChatVPet-qw4-96e-v2-GGUF/README_en.md)）

### ChatVPet-qw35-9B-v1（2026-11-24，正式版）

本版提供中文桌宠萝莉斯的对白模型。它基于 Qwen3.5-9B，合并 ChatVPet 第 24 步适配器，并采用 P2 权重编辑。在选版的 48 道盲题上，第 24 步原模型通过 29 道，P2 通过 33 道。两版在应该查日记的 18 道题上均全部答对。连续改名仍可能答错，例如把花铲改名为“柚白”后，模型可能忘记或写错这个名字。

使用 Transformers 可加载完整 BF16。使用 llama.cpp 可选 Q4_K_M、Q5_K_M 或 Q6_K；看图时另载同版本 F16 视觉投影。各包附有模型卡、`system_prompt.txt` 和 SHA-256 清单。对白按包内模板直接生成，复现实测时使用贪心解码，最多生成 150 个 token。

桌宠部署推荐 Q5_K_M 负责对白，并为购买、查价等游戏操作配置独立的工具调用模型。这样配置时，模拟桌宠的 21 项联调全部通过，涵盖问候、预算、日记检索和截图续答。Q5_K_M 同时兼任操作模型时仅通过 9 项，主要问题是缺少工具回执。

模型已发布至 Hugging Face：

- BF16 完整权重：[LorisYounger/ChatVPet-qw35-9B-v1](https://huggingface.co/LorisYounger/ChatVPet-qw35-9B-v1)（仓库内模型卡：[BF16 模型卡](docs/models/ChatVPet-qw35-9B-v1/README.md)）
- GGUF 量化版（推荐本地部署）：[LorisYounger/ChatVPet-qw35-9B-v1-GGUF](https://huggingface.co/LorisYounger/ChatVPet-qw35-9B-v1-GGUF)（仓库内模型卡：[GGUF 模型卡](docs/models/ChatVPet-qw35-9B-v1-GGUF/README.md)）

### ChatVPet_v0.11 (2024/05/15)

基于目前 3080 条简体中文数据计算而来. 效果看上去还可以, 不过可能是因为**ChatGLM-6B**的缘故,说话有概率夹杂一堆英文

![image-20240515131149043](README.assets/image-20240515131149043.png)

后续应该还是要准备一些用户提交的期望数据再次训练下, 以及做点奖励模型训练
