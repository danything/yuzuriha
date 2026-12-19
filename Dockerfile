FROM oven/bun:1.5.0-slim AS base
WORKDIR /usr/src/app
EXPOSE 5173
ENV TZ=Asia/Tokyo

# maplibre-gl と @sveti/blades は devDependency。dist と CSS を assets/ へ写すためだけに要る。
# サーバ (と CLI の app.ts) は bun build --compile --trim で 1 つの実行ファイルにする。
FROM base AS builder
COPY package.json bun.lock ./
RUN bun i --frozen-lockfile
COPY . .
RUN bun build-web.ts && bun build server.ts --compile --trim --outfile /out/yuzuriha
# 実行の段にはシェルが無いので、PVC を被せる data/ はここで作って持ち主ごと写す。
RUN mkdir -p /out/data

# 実行はシェルもパッケージマネージャも無い distroless (glibc・CA 証明書・tzdata だけ)。
# TZ=Asia/Tokyo もそのまま効く。uid は slim の bun ユーザーと同じ 1000:1000 のままにして、
# 今の PVC をそのまま書けるようにする。読むのは作業ディレクトリの index.html・assets/・data/。
FROM gcr.io/distroless/base-nossl-debian13:latest@sha256:aab9cf53da97798026be648b5437aedac7ea65ef03cdc43b2a5f362e07f4f603
WORKDIR /usr/src/app
EXPOSE 5173
ENV TZ=Asia/Tokyo
USER 1000:1000
COPY --from=builder /out/yuzuriha ./
COPY --from=builder --chown=1000:1000 /out/data ./data
COPY --from=builder /usr/src/app/index.html ./
COPY --from=builder /usr/src/app/assets ./assets
# 引数を付けると app.ts の CLI として動く (README の「自宅クラスタでの運用」)
ENTRYPOINT ["/usr/src/app/yuzuriha"]
