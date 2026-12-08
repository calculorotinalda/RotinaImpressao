# RotinaImpressao
### Professional Printer Management — *Controlo total. Impressão sem complicações.*

Software profissional em **C# / .NET 8 (WPF + WebView2)** para gestão, manutenção, diagnóstico inteligente, auditoria de rede e controlo de filas de impressoras no **Windows 10 e Windows 11 (64 bits)**.

---

## Funcionalidades Implementadas

### Gestão Principal & Tempo Real
- Listagem completa de todas as impressoras instaladas no Windows (WMI + Win32 Print Spooler API + `System.Printing`).
- Consulta detalhada de fabricante, modelo, endereço IP, porta, controlador, estado, fila e propriedades avançadas (duplex, cor, DPI, tamanhos de papel, spooling, bidirecional).
- Alteração da porta de impressão de qualquer impressora.
- Definição da impressora predefinida do Windows.
- Colocar impressoras online e recuperação do estado offline quando suportado pelo Windows.
- Impressão de página de teste (Windows Test Page + fallback diagnóstico formatado).
- Reinício e arranque do serviço **Windows Print Spooler** com deteção de privilégios e elevação UAC.
- Atualização automática em tempo real do estado das impressoras e das filas sem reiniciar a aplicação.

### Gestão de Filas de Impressão
- Monitorização global e individual de filas em tempo real.
- Eliminação individual de trabalhos e limpeza completa da fila (com confirmação).
- Pausar e retomar filas, abertura da fila nativa do Windows e inspeção detalhada de trabalhos.
- Deteção automática de trabalhos bloqueados/retidos e trabalhos com erros, com limpeza em lote mediante confirmação.

### Diagnóstico Inteligente & Conectividade de Rede
- **Centro de Diagnóstico Inteligente**: audita Spooler, estado da impressora, porta, Ping ICMP, portas TCP (9100, 515, 631), trabalhos bloqueados, comunicação, controlador e configuração — atribuindo pontuação de saúde (0–100) e correção automática assistida.
- **Scanner Automático de Rede Local**: deteta impressoras na sub-rede local através das portas 9100, 515 e 631 com resolução DNS e identificação de modelo via banner HTTP.
- Deteção direcionada por endereço IP, teste ICMP (Ping com latência min/média/máx e perda) e teste de portas TCP.
- Auditoria de portas TCP/IP mal configuradas (SNMP a causar falsos offline, portas órfãs, hosts inacessíveis).

### Portas, Controladores, Relatórios & Backups
- Criação, edição e eliminação segura de portas Standard TCP/IP não utilizadas.
- Inventário completo de controladores instalados com deteção de drivers potencialmente problemáticos (ficheiros ausentes, v2/v3 legados, genéricos).
- Exportação do inventário completo para **CSV (UTF-8 Excel)** e **HTML corporativo**.
- Geração de **Relatórios Técnicos de Diagnóstico em PDF** (multipágina, pontuação visual e recomendações).
- **Cópia de Segurança e Restauro** de configurações das impressoras e portas TCP/IP em formato JSON validado.

### Segurança, UX & Personalização
- Interface moderna com temas **Escuro** e **Claro**, CSS Grid/Flexbox, glassmorphism moderado, pesquisa instantânea, toasts e modais de confirmação.
- Deteção automática de privilégios de administrador e elevação UAC sob pedido.
- Validação rigorosa de entradas, registo persistente de auditoria administrativa e inicialização opcional com o Windows.

---

## Arquitetura da Solução

```text
RotinaImpressao/
├── RotinaImpressao.sln
├── src/
│   ├── RotinaImpressao.App/             # Host WPF + WebView2 + Ponte JSON-RPC + Recursos UI embebidos
│   ├── RotinaImpressao.Core/            # Modelos, contratos (interfaces) e validação de entradas
│   ├── RotinaImpressao.Infrastructure/  # Logging persistente, definições, UAC e caminhos
│   ├── RotinaImpressao.PrinterManager/  # Win32 winspool.drv, WMI, System.Printing, Spooler, Portas & Drivers
│   ├── RotinaImpressao.Diagnostics/     # Diagnóstico Inteligente, Scanner de Rede, Ping ICMP e TCP
│   └── RotinaImpressao.Services/        # Dashboard, Relatórios CSV/HTML, Gerador PDF nativo e Backup/Restauro
├── tests/
│   └── RotinaImpressao.Tests/           # Testes automatizados xUnit dos serviços principais
├── UI/                                  # Interface HTML5 / CSS3 / JavaScript modular
├── Resources/RotinaImpressao.ico        # Ícone multi-resolução (16px a 256px)
├── Installer/RotinaImpressao.iss        # Script do instalador Windows (Inno Setup 6)
├── dist/
│   ├── Portable/RotinaImpressao.exe     # Executável Single-File portátil (Self-Contained)
│   └── Installer/RotinaImpressao_Setup.exe
└── build.ps1                            # Pipeline completo de compilação, testes e empacotamento
```

---

## Requisitos para Recompilar

- **Windows 10 ou Windows 11 (64 bits)**
- **.NET 8 SDK** (ou superior)
- **Inno Setup 6** (para gerar o instalador `RotinaImpressao_Setup.exe`)
- **Microsoft Edge WebView2 Runtime** (pré-instalado no Windows 10/11)

## Como Compilar e Gerar Distribuições

Execute na raiz do projeto em PowerShell:

```powershell
.\build.ps1
```

Para personalizar versão ou fabricante:

```powershell
.\build.ps1 -Version "1.0.0" -Publisher "RotinaImpressao"
```

O script executa automaticamente:
1. Verificação do .NET SDK e da solução.
2. Restauro NuGet e compilação em `Release`.
3. Execução da suite de testes automatizados (`dotnet test`).
4. Publicação **Single-File Self-Contained** (`win-x64`) com o ícone integrado -> `dist\Portable\RotinaImpressao.exe`.
5. Compilação do instalador Windows com **Inno Setup** -> `dist\Installer\RotinaImpressao_Setup.exe`.

### Instalação Silenciosa

```powershell
.\dist\Installer\RotinaImpressao_Setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
```
