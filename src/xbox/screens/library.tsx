import type { Params } from "../nav";

export function LibraryScreen({ params }: { params: Params }) {
  return <div className="page">{params.library}</div>;
}
