import { LogoObject } from "@payzo/ui/logo-object"
import { Component, createRef } from "react"
import { becomeBar, drop, fall, grow, lookAt, open, shrink } from "./movement"
import { Things } from "./things"
import "./stage.css"

type StageProps = {
  /** The first screen is open. Otherwise this is the bar at the bottom. */
  isOpen: boolean
}

type StageState = {
  /** The logo in 3D is here. The things come after it. */
  hasLogo: boolean
  /** Somebody has seen the first screen. */
  wasOpen: boolean
}

/**
 * The picture on the first screen, which is the bar at the bottom, five times as large. It stays in the page from
 * the first screen to the last step of the sign-in, so that it can grow and shrink. Nothing in it can be tapped, and a
 * screen reader leaves it out.
 *
 * A class, because only a class can look at the screen right before React changes it (`getSnapshotBeforeUpdate`).
 */
export class Stage extends Component<StageProps, StageState> {
  state = { hasLogo: false, wasOpen: false }
  stage = createRef<HTMLDivElement>()
  openedAt = 0

  /** The things wait inside the ball while somebody signs in. Whoever never saw the first screen doesn't get them. */
  static getDerivedStateFromProps(props: StageProps, state: StageState) {
    return props.isOpen && !state.wasOpen ? { wasOpen: true } : null
  }

  componentDidMount() {
    if (!this.props.isOpen) return
    this.openedAt = performance.now()
    open(this.stage.current!)
  }

  getSnapshotBeforeUpdate({ isOpen }: StageProps) {
    return isOpen === this.props.isOpen ? null : lookAt(this.stage.current!)
  }

  componentDidUpdate(
    _: StageProps,
    __: StageState,
    before: ReturnType<typeof lookAt> | null,
  ) {
    if (before) (this.props.isOpen ? grow : shrink)(this.stage.current!, before)
  }

  componentWillUnmount() {
    if (!this.props.isOpen) becomeBar(this.stage.current!)
  }

  since = () => performance.now() - this.openedAt

  render() {
    const { isOpen } = this.props
    const { hasLogo, wasOpen } = this.state
    return (
      <div
        ref={this.stage}
        aria-hidden
        dir="ltr"
        data-moves-itself
        data-stage={isOpen ? "open" : "bar"}
      >
        <div data-part="place">
          <span
            data-part="ground"
            className={`before:border before:border-transparent before:bg-structure before:seat ${isOpen ? "" : "before:rounded-t-bar"}`}
          />
          <span data-part="ball" className="rounded-full" />
          <div data-part="logo">
            <LogoObject
              className="w-full"
              onArrive={() => {
                if (isOpen) drop(this.stage.current!, this.since())
                this.setState({ hasLogo: true })
              }}
            />
          </div>
          {hasLogo && wasOpen ? (
            <Things
              onArrive={(thing, place) => {
                if (isOpen) fall(thing, place, this.since())
              }}
            />
          ) : null}
        </div>
      </div>
    )
  }
}
