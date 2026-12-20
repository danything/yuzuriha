# syntax=docker/dockerfile:1
# .NET 版 (移行の途中)。配るイメージは今はまだ Dockerfile (Bun)。移し終えたらこれを Dockerfile にする。
# 画面の TS と CSS は Bun で検査・圧縮してから実行ファイルに埋め込む (Bun は組む段だけ)。
#
#   docker build -f dotnet.Dockerfile --target test .   # 画面の検査、C# の整形の確かめと単体テスト
#   docker build -f dotnet.Dockerfile --target e2e .    # e2e/ を AOT の実行ファイルに流す

ARG SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:11.0.101-resolute-aot

# 画面の TS と CSS: lint・整形・型・試験をしてから wwwroot へ書き出す。どの CPU 向けでも同じものなので組むマシンで動かす
FROM --platform=$BUILDPLATFORM oven/bun:1.5.0-slim AS client
WORKDIR /src/client
COPY src/Yuzuriha/client/package.json src/Yuzuriha/client/bun.lock ./
RUN bun i --frozen-lockfile
COPY src/Yuzuriha/client/ ./
COPY src/Yuzuriha/wwwroot/ ../wwwroot/
RUN bun lint && bun fmt --check && bun check && bun test && bun run bundle

FROM ${SDK_IMAGE} AS test
WORKDIR /src
COPY global.json Directory.Build.props Yuzuriha.slnx ./
COPY src/Yuzuriha/ src/Yuzuriha/
COPY tests/ tests/
COPY --from=client /src/wwwroot/ src/Yuzuriha/wwwroot/
RUN dotnet format Yuzuriha.slnx --verify-no-changes && dotnet run --project tests/Yuzuriha.Tests

FROM ${SDK_IMAGE} AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY src/Yuzuriha/Yuzuriha.csproj src/Yuzuriha/
RUN dotnet restore src/Yuzuriha/Yuzuriha.csproj -r linux-x64
COPY src/Yuzuriha/ src/Yuzuriha/
COPY --from=client /src/wwwroot/ src/Yuzuriha/wwwroot/
RUN dotnet publish src/Yuzuriha/Yuzuriha.csproj -c Release --no-restore -r linux-x64 -p:CopyOutputSymbolsToPublishDirectory=false -o /out/app

# e2e: Bun 版と同じ試験 (配信は外から HTTP で叩くだけ、収集は引数を付けて動かすだけ) を AOT の実行ファイルに流す
FROM oven/bun:1.5.0-slim AS e2e
WORKDIR /usr/src/app
COPY e2e/ e2e/
COPY tests/Yuzuriha.Tests/Fixtures/golden/ tests/Yuzuriha.Tests/Fixtures/golden/
COPY --from=build /out/app/Yuzuriha .e2e-bin/
RUN YUZURIHA_BIN=/usr/src/app/.e2e-bin/Yuzuriha bun test e2e
