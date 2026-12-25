import type { Params } from "../nav";

export function DetailScreen({ params }: { params: Params }) {
  return <div className="page">{params.id}</div>;
}

export function SeasonScreen({ params }: { params: Params }) {
  return <div className="page">{params.id}</div>;
}
