<p align="center"><img src="lume.png" width="128" alt="Ícone do Lume Widget"></p>

# Lume Widget

Widgets em cápsulas para o Windows, na barra de tarefas ou no topo da tela.

**Ele fica dentro da barra de tarefas do Windows**, ao lado do botão Iniciar, sem ocupar espaço na tela. Passe o mouse em uma cápsula para ver os detalhes.

![O Lume Widget dentro da barra de tarefas do Windows, com os detalhes da placa de vídeo abertos](imagens/barra-de-tarefas.png)

Se preferir, deixe a barra no topo da tela:

![A barra no topo da tela, com a bandeja de jogos aberta](imagens/bandeja-de-jogos.png)

## Baixar

**[Baixar o instalador](https://github.com/shortssabedoria/lume-widget/releases/latest/download/Instalar-Lume-Widget.exe)**

Precisa de Windows 10 (versão 1809 ou mais novo) ou Windows 11, de 64 bits. Não é preciso instalar mais nada nem ter senha de administrador.

O instalador ainda não tem assinatura digital, então o Windows pode mostrar "O Windows protegeu o computador". Clique em **Mais informações** e depois em **Executar assim mesmo**.

## Atualizações

O Lume avisa quando sai uma versão nova. Clique em **Atualizar agora** no menu: ele baixa o instalador desta página, confere se o arquivo é idêntico ao publicado, instala e abre de novo, com seus ajustes.

Para isso, ele consulta as versões publicadas aqui no GitHub ao abrir e a cada 12 horas, sem enviar nenhum dado seu. Para desligar, abra o menu, vá em **Lugar** e apague **Avisar quando sair versão nova**.

## O que ele mostra

- **CPU, memória, disco e rede**
- **GPU:** uso e temperatura (placas NVIDIA)
- **Mídia:** o que está tocando em qualquer player, com capa e controles
- **Som:** volume e troca da saída de áudio
- **Jogos:** bandeja com os jogos instalados (Steam, Riot, Epic e outros) e o Modo de Jogo do Windows
- **Baterias:** controle e headset Logitech (com o G HUB aberto)
- **Atalhos:** seus programas a um clique

Clique com o botão direito na barra para abrir o menu: lá você acende, apaga e arrasta as cápsulas, troca o tema e escolhe onde a barra fica.

| Suas cápsulas | Temas |
|---|---|
| ![Menu com a barra e as opções da cápsula escolhida](imagens/menu-barra.png) | ![Menu com os oito temas](imagens/menu-tema.png) |

## Compilar

Precisa do [.NET SDK 10](https://dotnet.microsoft.com/download) e, para o instalador, do [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
dotnet build
.\instalador\gerar.ps1
```

Para criar um widget novo, escreva uma classe derivada de `Widget` e registre-a em `WidgetCatalog`, no arquivo `Widgets.cs`.

Para publicar uma versão, mude `<Version>` em `LumeWidget.csproj` e envie uma tag com o mesmo número (`v1.6.0`). O GitHub gera o instalador e cria a release.

## Licença

Copyright (C) 2026 shortssabedoria

O Lume Widget é software livre, sob a [GNU GPL](LICENSE), versão 3 ou, se você preferir, qualquer versão posterior. Você pode usar, estudar, mudar e distribuir. Quem distribuir uma versão modificada precisa manter esta licença e oferecer o código dela. O programa vem sem nenhuma garantia.
