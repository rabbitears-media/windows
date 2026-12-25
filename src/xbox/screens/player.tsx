import type { Params } from "../nav";

export function PlayerScreen({ params }: { params: Params }) {
  return <div className="page">{params.id}</div>;
}
