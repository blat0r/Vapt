<img src="assets/Vapt.png" width="72" alt="" align="left" />

# Vapt

Um otimizador para Windows que mostra o seu PC, diz o que está errado e conserta o que você deixar.

<br clear="left" />

![Início do Vapt: o PC desenhado com as peças detectadas, as leituras de cada uma e o check-up ao lado](docs/screenshots/inicio.png)

O Vapt detecta as peças do computador e desenha a máquina com elas: quantas placas de vídeo, quantos discos e de que tipo, os pentes de memória, se é desktop ou notebook. As leituras saem de setas apontando para a peça certa. Amarelo só aparece quando algo precisa de atenção.

## Baixar

| Versão | Situação | Download |
|---|---|---|
| **1.2.2** | Estável, o visual anterior | [Instalador](https://github.com/blat0r/Vapt/releases/download/v1.2.2/Vapt.App-win-Setup.exe) |
| **2.0 beta 1** | O que está nestas imagens, em teste | [Instalador](https://github.com/blat0r/Vapt/releases/download/v2.0.0-beta.1/Vapt.App-beta-Setup.exe) · [notas](https://github.com/blat0r/Vapt/releases/tag/v2.0.0-beta.1) |

Windows 10 (2004 ou mais novo) e 11, 64 bits. Não precisa instalar mais nada antes.

O instalador ainda não tem assinatura digital. O Windows vai mostrar "O Windows protegeu o computador": clique em **Mais informações** e depois em **Executar assim mesmo**.

O texto e as imagens abaixo são da 2.0.

## O que ele faz

**Liberar espaço.** Limpa temporários e caches, mostra num mapa o que ocupa o disco e acha arquivos repetidos pelo conteúdo.

**Acelerar.** Ajustes do Windows que dá para desfazer, o que abre junto com o sistema e um turbo que fecha programas antes do jogo.

**Limpar o Windows.** Tira apps de fábrica, anúncios, coleta de dados, Copilot e Recall, o recurso que fotografa a tela.

**Programas.** Desinstala e procura as sobras, atualiza tudo de uma vez e instala o básico depois de formatar.

**Hardware.** Saúde dos discos, sensores, benchmark, teste de estabilidade, overclock de placas NVIDIA e FPS por cima do jogo.

**Ferramentas.** Teste de internet que diz se o problema é o Wi-Fi ou o provedor, pendrive de boot e reparo do Windows.

<table>
<tr>
<td width="50%"><img src="docs/screenshots/ficha.png" alt="Ficha da placa de vídeo, aproximada no desenho" /></td>
<td width="50%"><img src="docs/screenshots/notebook.png" alt="O mesmo Início num notebook" /></td>
</tr>
<tr>
<td>Clique numa peça para ver de perto.</td>
<td>Num notebook, o desenho é outro.</td>
</tr>
</table>

## Antes de mexer no seu PC

- Todo conserto mostra o que vai mudar e espera a sua confirmação.
- Os ajustes guardam o valor original. Dá para desfazer um por um, inclusive depois, pelo Histórico.
- Arquivo apagado não volta. O Vapt avisa, deixa a Lixeira separada e desmarcada, e nunca toca em senhas, cookies ou documentos.
- Apps removidos voltam pela Microsoft Store, mas sem o que estava guardado neles.
- Ele não limpa registro, não promete liberar memória e não mexe no antivírus. Essas coisas não deixam o PC mais rápido.

## Perguntas

**Precisa de administrador?**
Não para abrir. Sem ele, o Vapt mexe só na sua conta. Para mudar o sistema ou ler a temperatura do processador, ele explica e pede uma permissão.

**Instala algum driver?**
Só se você permitir. A temperatura do processador precisa do PawnIO, um leitor de sensores de código aberto que vai junto com o Vapt.

**Manda dados para algum lugar?**
Não. Ele usa a internet para procurar versões novas aqui no GitHub e, quando você pede, para o teste de velocidade e para atualizar programas.

**Quem tem a 1.2 recebe a beta sozinho?**
Não. A beta é um canal separado, e quem está nela passa para a 2.0 final quando ela sair.

**Como volto da beta para a 1.2?**
Desinstale e instale a 1.2.2. Seus ajustes e backups ficam no PC.

## Compilar

Precisa do .NET 10 SDK. O código da 2.0 está no ramo `beta-2.0`.

```powershell
git clone -b beta-2.0 https://github.com/blat0r/Vapt.git
cd Vapt
dotnet build Vapt.slnx
dotnet test tests\Vapt.Core.Tests
.\scripts\run.ps1
```

`.\scripts\pack.ps1 -Channel beta` gera o instalador em `artifacts\releases`. Na compilação de desenvolvimento, `--pc intel`, `gamer`, `simples`, `mini`, `vm` ou `arm` mostra o Início com outro computador.

## Licença

[GPL-3.0-or-later](LICENSE). Avisos de terceiros em [NOTICE.md](NOTICE.md).
