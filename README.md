# SpeedTray

Teste de velocidade de internet que fica na bandeja do Windows. Um clique mede ping, download e upload, sem abrir o navegador.

## Recursos

- Mede ping, variação do ping, download e upload em cerca de 20 segundos.
- Mostra um gráfico da velocidade ao vivo.
- Guarda os 100 últimos resultados e mostra os 5 mais recentes.
- Avisa por notificação quando o teste termina com a janela fechada.
- Segue o visual do Windows 11: fundo Acrylic, cor de destaque e tema claro ou escuro do sistema.
- Pode iniciar junto com o Windows.

## Requisitos

- Windows 11. O fundo translúcido precisa da versão 22H2 ou mais nova; nas anteriores, o fundo fica sólido.
- [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0) para usar, ou o SDK do .NET 9 para compilar.

## Instalação

```powershell
git clone https://github.com/JoaoVictorCalaca/speed-tray.git
cd speed-tray
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o dist
.\dist\SpeedTray.exe
```

O executável fica em `dist\SpeedTray.exe`. Se mudar o arquivo de pasta, marque "Iniciar com o Windows" de novo.

## Como usar

| Ação | Resultado |
|---|---|
| Clique esquerdo no ícone | Abre ou fecha a janela |
| Clique direito no ícone | Menu: Testar agora, Abrir, Iniciar com o Windows e Sair |
| `Esc` ou clique fora | Esconde a janela; um teste em andamento continua |

O Windows 11 costuma esconder ícones novos na setinha `^` da barra de tarefas. Arraste o ícone para a barra para deixá-lo sempre visível.

## Como a medição funciona

O app usa os servidores públicos do [speed.cloudflare.com](https://speed.cloudflare.com).

- **Ping:** mediana de 12 requisições, descontando o tempo informado pelo servidor.
- **Download:** 6 conexões paralelas por 9 segundos.
- **Upload:** 4 conexões paralelas por 9 segundos.

Os 2 primeiros segundos de download e de upload ficam fora da média, porque a conexão ainda está acelerando.

> **Consumo de dados:** o teste usa o máximo da conexão, cerca de 110 MB por fase a 100 Mbps. Cuidado em redes com franquia.

### Limitações

- Se a internet cair no meio do teste, o aviso só aparece quando o tempo do teste acaba.
- Uma queda nos últimos segundos do upload pode resultar em um valor menor que o real, em vez de um erro.
- Muitos testes seguidos podem ser bloqueados por alguns minutos pelo servidor.

## Dados

O histórico fica só no seu computador, em `%LOCALAPPDATA%\SpeedTray\historico.json`. Durante o teste, o app se conecta apenas à Cloudflare.

## Estrutura

| Arquivo | Função |
|---|---|
| `SpeedTester.cs` | Medição de ping, download e upload |
| `MainWindow.xaml` e `.cs` | Janela, gráfico e lista de resultados |
| `App.xaml.cs` | Ícone da bandeja, menu e instância única |
| `History.cs` | Leitura e gravação do histórico |
| `Native.cs` | Efeitos visuais do Windows 11 |
| `icon.ps1` | Gera o `icon.ico` |

Feito em C# com WPF e .NET 9, sem dependências externas.
