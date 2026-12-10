# Stage Tour — Remapeador

Ferramenta para **Windows** que remapeia **teclas** e **botões de controle** do jogo *Stage Tour*.
**Nenhum arquivo do jogo é alterado** — tudo funciona por fora, com hooks e um controle virtual.

> 🇧🇷 [Português](#-português) · 🇺🇸 [English](#-english)

---

## 🇧🇷 Português

### O que é

O **Stage Tour Remapeador** (`StageTourRemap.exe`) tem duas abas:

| Aba | Para que serve |
| --- | --- |
| **Teclado** | Troca as teclas do jogo pelas teclas que **você** quiser usar |
| **Controle (cores)** | Troca qual botão do seu controle toca cada cor no modo **"Controle: clássico"** |

Como funciona (sem tocar no jogo):

- **Teclado:** instala um *hook* de teclado de baixo nível do Windows e reenvia a tecla escolhida via `SendInput`, só enquanto o jogo está em foco.
- **Controle:** lê controles Xbox pelo XInput e DualSense (PS5) diretamente por HID, via USB ou Bluetooth, cria um **controle virtual de Xbox 360** (ViGEmBus) com os botões trocados e esconde o controle real do jogo (HidHide).

### Requisitos

- **Windows 10/11 (64 bits)**
- **.NET Framework 4.x** (já vem no Windows)
- Para a aba **Controle (cores)**:
  - [**ViGEmBus**](https://github.com/nefarius/ViGEmBus/releases) — cria o controle virtual (obrigatório)
  - [**HidHide**](https://github.com/nefarius/HidHide/releases) — esconde o controle real do jogo (opcional, mas recomendado)
- O jogo **Stage Tour** instalado (obtido por conta própria)

### Download

**Opção 1 — Baixar o ZIP (mais fácil):**

1. Abra https://github.com/rkalbuqp/Stage_Tour
2. Clique no botão verde **`Code`** → **`Download ZIP`**
3. Extraia o ZIP em qualquer pasta

**Opção 2 — Clonar com Git:**

```bash
git clone https://github.com/rkalbuqp/Stage_Tour.git
```

O executável fica em:

```
Stage_Tour/Remapeador/StageTourRemap.exe
```

### Como usar — aba Teclado

1. Abra **`StageTourRemap.exe`** e deixe-o aberto enquanto joga.
2. Clique em **"Adicionar remap"**: aperte primeiro a tecla que **você** quer usar e depois a tecla **original** do jogo que ela deve substituir.
3. Marque **"Remap ativado"**. Use **F12** a qualquer momento para ligar/desligar.
4. Com **"Só quando o Stage Tour estiver em foco"** marcado (padrão), o remap só vale com o jogo em primeiro plano.
5. Para bloquear uma tecla, use **"Bloquear uma tecla"**.

### Como usar — aba Controle (cores)

1. No jogo, deixe o esquema de controle em **"Controle: clássico"**.
2. Abra **`StageTourRemap.exe`** e vá para a aba **"Controle (cores)"**.
3. Escolha qual botão do seu controle toca cada cor, ou clique em **"Padrão de fábrica (PS2)"**:
   - Verde `LT`, Vermelho `LB`, Amarelo `RB`, Azul `RT`, Laranja `A`
   - No DualSense: `L2`, `L1`, `R1`, `R2`, `✕`
4. Marque **"Remap do controle ativado"**. As luzes acendem quando você toca cada cor.
5. Com **"Trocar os botões só durante a música"** marcado (padrão), a troca só vale enquanto a música toca — **nos menus** o controle fica com os botões originais (`A`/`✕` confirma). O programa sabe disso lendo o `Player.log` do jogo, sem mexer em nada dele.
6. Ative o remapeador antes de abrir o jogo. Se o jogo já estava aberto, reinicie-o para reconhecer o controle virtual.

No esquema **"Controle: clássico"** para PC, os destinos das cinco cores são direcional esquerdo, direcional para cima, `X`, `Y` e `B` no Xbox virtual. O preset **"Original do jogo"** usa esses mesmos botões como origem.

> Se o controle "sumir" em algum jogo, abra este programa e **desmarque** o remap do controle.

### Arquivos de configuração

Ficam ao lado do `.exe` e guardam suas escolhas automaticamente:

- `remap.ini` — remaps de teclado
- `controle.ini` — cores do controle
- `Nefarius.ViGEm.Client.dll` — **precisa** ficar na mesma pasta do `.exe`

### Compilar a partir do código-fonte

O código-fonte está em [`Remapeador/src`](Remapeador/src) (C# / .NET Framework):

- `StageTourRemap.cs` — aba Teclado (hook + `SendInput`)
- `Controle.cs` — aba Controle (XInput + ViGEmBus + HidHide)
- `DualSense.cs` — leitura nativa HID do DualSense por USB ou Bluetooth
- `compilar.bat` — script de build

Para recompilar, dê **duplo clique em `Remapeador/src/compilar.bat`** (usa o `csc.exe` do .NET Framework). O `StageTourRemap.exe` é gerado na pasta `Remapeador`.

---

## 🇺🇸 English

### What it is

**Stage Tour Remapper** (`StageTourRemap.exe`) is a **Windows** tool with two tabs:

| Tab | Purpose |
| --- | --- |
| **Teclado** (Keyboard) | Remaps the game's keys to the keys **you** want to use |
| **Controle (cores)** (Controller) | Remaps which controller button triggers each color in the game's **"Controle: clássico"** mode |

How it works (without touching the game):

- **Keyboard:** installs a low-level Windows keyboard *hook* and re-sends the chosen key via `SendInput`, only while the game is focused.
- **Controller:** reads Xbox controllers through XInput and DualSense (PS5) controllers directly through HID over USB or Bluetooth, creates a **virtual Xbox 360 controller** (ViGEmBus) with the buttons swapped, and hides the real controller from the game (HidHide).

### Requirements

- **Windows 10/11 (64-bit)**
- **.NET Framework 4.x** (bundled with Windows)
- For the **Controller** tab:
  - [**ViGEmBus**](https://github.com/nefarius/ViGEmBus/releases) — creates the virtual controller (required)
  - [**HidHide**](https://github.com/nefarius/HidHide/releases) — hides the real controller from the game (optional, recommended)
- The **Stage Tour** game installed (obtained on your own)

### Download

**Option 1 — Download the ZIP (easiest):**

1. Open https://github.com/rkalbuqp/Stage_Tour
2. Click the green **`Code`** button → **`Download ZIP`**
3. Extract the ZIP anywhere

**Option 2 — Clone with Git:**

```bash
git clone https://github.com/rkalbuqp/Stage_Tour.git
```

The executable is located at:

```
Stage_Tour/Remapeador/StageTourRemap.exe
```

### Usage — Keyboard tab

1. Open **`StageTourRemap.exe`** and keep it running while you play.
2. Click **"Adicionar remap"** (Add remap): first press the key **you** want to use, then press the game's **original** key it should replace.
3. Check **"Remap ativado"** (Remap enabled). Press **F12** anytime to toggle it on/off.
4. With **"Só quando o Stage Tour estiver em foco"** (Only while the game is focused) checked (default), the remap only applies while the game is in the foreground.
5. To block a key, use **"Bloquear uma tecla"**.

### Usage — Controller (colors) tab

1. In the game, set the control scheme to **"Controle: clássico"**.
2. Open **`StageTourRemap.exe`** and go to the **"Controle (cores)"** tab.
3. Pick which controller button triggers each color, or click **"Padrão de fábrica (PS2)"** (Factory default):
   - Green `LT`, Red `LB`, Yellow `RB`, Blue `RT`, Orange `A`
   - On DualSense: `L2`, `L1`, `R1`, `R2`, `✕`
4. Check **"Remap do controle ativado"** (Controller remap enabled). The lights turn on as you press each color.
5. With **"Trocar os botões só durante a música"** (Swap buttons only during the song) checked (default), the swap only applies while a song is playing — **in the menus** the controller keeps its original buttons (`A`/`✕` confirms). The tool knows this by reading the game's `Player.log`, without modifying anything in the game.
6. Enable the remapper before starting the game. If the game is already running, restart it so it recognizes the virtual controller.

In the PC **"Controle: clássico"** scheme, the five colors map to D-pad left, D-pad up, `X`, `Y`, and `B` on the virtual Xbox controller. The **"Original do jogo"** preset uses these same buttons as inputs.

> If your controller "disappears" in some other game, open this tool and **uncheck** the controller remap.

### Configuration files

Stored next to the `.exe` and saved automatically:

- `remap.ini` — keyboard remaps
- `controle.ini` — controller colors
- `Nefarius.ViGEm.Client.dll` — **must** stay in the same folder as the `.exe`

### Building from source

The source code is in [`Remapeador/src`](Remapeador/src) (C# / .NET Framework):

- `StageTourRemap.cs` — Keyboard tab (hook + `SendInput`)
- `Controle.cs` — Controller tab (XInput + ViGEmBus + HidHide)
- `DualSense.cs` — Native DualSense HID input over USB or Bluetooth
- `compilar.bat` — build script

To rebuild, **double-click `Remapeador/src/compilar.bat`** (it uses the .NET Framework `csc.exe`). The `StageTourRemap.exe` is produced in the `Remapeador` folder.

---

## Aviso legal / Legal notice

Este repositório contém **apenas** a ferramenta Remapeador e sua documentação. **Nenhum arquivo do jogo *Stage Tour* é distribuído aqui** — o jogo é propriedade da RedOctane Games e deve ser obtido por meios próprios.

*This repository contains **only** the Remapper tool and its documentation. **No *Stage Tour* game files are distributed here** — the game is the property of RedOctane Games and must be obtained on your own.*
