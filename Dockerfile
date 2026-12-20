# syntax=docker/dockerfile:1
# 配信も収集も .NET の実行ファイル 1 つ (Native AOT)。引数なしで配信、引数つきで収集 (deploy/cronjob.yaml)。
# 画面の TS と CSS は Bun で検査・圧縮してから実行ファイルに埋め込む (Bun は組む段だけ)。
#
#   docker build -t yuzuriha .
#   docker build --target test .   # 画面の検査、C# の整形の確かめと単体テスト
#   docker build --target e2e .    # tests/e2e/ を AOT の実行ファイルに流す

ARG SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:11.0.101-resolute-aot

# 画面の TS と CSS: lint・整形・型・試験をしてから wwwroot へ書き出す。どの CPU 向けでも同じものなので組むマシンで動かす
FROM --platform=$BUILDPLATFORM oven/bun:1.5.0-slim AS client
WORKDIR /src/client
COPY src/Yuzuriha/client/package.json src/Yuzuriha/client/bun.lock ./
RUN bun i --frozen-lockfile
COPY src/Yuzuriha/client/ ./
COPY src/Yuzuriha/wwwroot/ ../wwwroot/
RUN bun lint && bun fmt --check && bun check && bun test && bun run bundle
# 束ねて配る JS と CSS のライセンス (pmtiles は npm のパッケージに文が無いので licenses/ に置いている)
RUN mkdir -p /out/licenses/web/maplibre-gl /out/licenses/web/blades \
 && cp node_modules/maplibre-gl/LICENSE.txt /out/licenses/web/maplibre-gl/ \
 && cp node_modules/@sveti/blades/LICENSE.md /out/licenses/web/blades/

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
# 実行の段にはシェルが無いので、PVC を被せる data/ はここで作って持ち主ごと写す
RUN mkdir -p /out/data
# 実行ファイルに入る .NET の実行環境と NuGet のパッケージのライセンス (licenses/dotnet/<パッケージ>/)
RUN mkdir -p /out/licenses/dotnet/runtime && cp /usr/share/dotnet/LICENSE.txt /usr/share/dotnet/ThirdPartyNotices.txt /out/licenses/dotnet/runtime/ \
 && cd /root/.nuget/packages && for d in */*/; do \
      p="/out/licenses/dotnet/${d%%/*}" && mkdir -p "$p" && cp "$d"*.nuspec "$p/" \
      && find "$d" -maxdepth 1 -type f \( -iname 'license*' -o -iname '*notice*' \) -exec cp -t "$p/" {} + || exit 1; \
    done
# nuspec に文を同梱しないものは上流のタグから文を取る
ADD --chmod=644 --checksum=sha256:6da3ab781b570d2c45102e74b366c0be0eb758ed0205c3b23093d6ac2231d394 https://raw.githubusercontent.com/AngleSharp/AngleSharp/v1.11.2/LICENSE /out/licenses/dotnet/anglesharp/
ADD --chmod=644 --checksum=sha256:df1ead8112405db9f2abd4714c3cb90e4615246da5bb345431ed25c198647492 https://raw.githubusercontent.com/DamianEdwards/RazorSlices/v0.12.2/LICENSE /out/licenses/dotnet/razorslices/

# e2e: 配信は外から HTTP で叩くだけ、収集は引数を付けて動かすだけ (Bun 版にも同じ試験を流して振る舞いを固めた)
FROM oven/bun:1.5.0-slim AS e2e
WORKDIR /src/tests/e2e
COPY tests/e2e/package.json tests/e2e/bun.lock ./
RUN bun i --frozen-lockfile
COPY tests/e2e/ ./
COPY tests/Yuzuriha.Tests/Fixtures/golden/ ../Yuzuriha.Tests/Fixtures/golden/
COPY --from=build /out/app/Yuzuriha /usr/local/bin/yuzuriha
RUN bun lint && bun fmt --check && bun check && YUZURIHA_BIN=/usr/local/bin/yuzuriha bun test

# シェルもパッケージマネージャも無い chiseled (glibc・OpenSSL・CA 証明書だけ)。AOT の実行ファイルは .NET の実行環境が要らないので runtime-deps。
# tzdata は入れない (時刻は UTC でしか扱わない。毎朝 9 時の収集は CronJob の timeZone が決める)
FROM mcr.microsoft.com/dotnet/runtime-deps:11.0.1-resolute-chiseled@sha256:35afbb04b2c3bef1648e794eec329de7124c1bc492fcfd3e600dbd704e5e8f90
WORKDIR /usr/src/app
EXPOSE 5173
# 土台の ASPNETCORE_HTTP_PORTS (8080) は使わない (PORT か 5173 で待ち受ける。残すと起動のたびに上書きの警告が出る)
ENV ASPNETCORE_HTTP_PORTS=
USER 65532:65532
COPY --from=build --chown=65532:65532 /out/data ./data
COPY --from=build /out/app/Yuzuriha /usr/local/bin/yuzuriha
COPY --from=build /out/licenses ./licenses
COPY --from=client /out/licenses/web ./licenses/web
COPY LICENSE ./licenses/yuzuriha/
COPY licenses/ ./licenses/web/
ENTRYPOINT ["/usr/local/bin/yuzuriha"]
