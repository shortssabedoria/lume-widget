<p align="center"><img src="lume.png" width="128" alt="Ícone do Lume Widget"></p>

# Lume Widget

Widgets em cápsulas para o Windows, na barra de tarefas ou no topo da tela.

## Baixar

**[Baixar o instalador](https://github.com/shortssabedoria/lume-widget/releases/latest/download/Instalar-Lume-Widget.exe)**

Precisa de Windows 10 (versão 1809 ou mais novo) ou Windows 11, de 64 bits. Não é preciso instalar mais nada nem ter senha de administrador.

O instalador ainda não tem assinatura digital, então o Windows pode mostrar "O Windows protegeu o computador". Clique em **Mais informações** e depois em **Executar assim mesmo**.

## O que ele mostra

- **CPU, memória, disco e rede**
- **GPU:** uso e temperatura (placas NVIDIA)
- **Mídia:** o que está tocando em qualquer player, com capa e controles
- **Som:** volume e troca da saída de áudio
- **Jogos:** bandeja com os jogos instalados (Steam, Riot, Epic e outros) e o Modo de Jogo do Windows
- **Baterias:** controle e headset Logitech (com o G HUB aberto)
- **Atalhos:** seus programas a um clique

Clique com o botão direito na barra para abrir o menu: lá você acende, apaga e arrasta as cápsulas, troca o tema e escolhe onde a barra fica.

## Compilar

Precisa do [.NET SDK 10](https://dotnet.microsoft.com/download) e, para o instalador, do [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
dotnet build
.\instalador\gerar.ps1
```

Para criar um widget novo, escreva uma classe derivada de `Widget` e registre-a em `WidgetCatalog`, no arquivo `Widgets.cs`.

Para publicar uma versão, mude `<Version>` em `LumeWidget.csproj` e envie uma tag com o mesmo número (`v1.6.0`). O GitHub gera o instalador e cria a release.
