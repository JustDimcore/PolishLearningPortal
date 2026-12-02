/** Holds the place of a side column while its data loads, so the reading column does not move sideways. */
export function SideColumnPlaceholder() {
  return <div aria-hidden="true" data-print="hide" className="hidden md:pen-edge-r md:block md:max-w-[280px] md:flex-[1_1_240px]" />
}
