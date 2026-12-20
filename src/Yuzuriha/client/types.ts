/** map.json の 1 件 (サーバーの Collect/Source.cs の MapProperty と同じ形) */
export type MapProperty = {
  /** 取得元をまたいで一意にするため "fm:960160" のように前置する */
  id: string;
  source: string;
  url: string;
  title: string;
  status: string;
  type: string;
  prefecture: string;
  city: string;
  /** 地方。サーバーが都道府県から埋める */
  region: string;
  address: string;
  lat: number;
  lng: number;
  /** 円。0円前提のサイトでも1円掲載などがあるので数値で持つ */
  price: number;
  builtYear: string | null;
  views: number;
  favorites: number;
  notes: string[];
  publishedAt: string;
  /** 掲載元の画像。無ければ null */
  image: string | null;
  /** 座標を住所から推定した場合、一致した住所。掲載元の座標を使ったときは null */
  approx: string | null;
};
