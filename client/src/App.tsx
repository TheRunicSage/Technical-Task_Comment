import CommentSection from './components/CommentSection'

export default function App() {
  return (
    <main className="page">
      <article className="post">
        <h1>Why Sourdough Needs Patience</h1>
        <p className="post-meta">Demo blog post — the comment section below is the deliverable</p>
        <p>
          Good sourdough is mostly waiting. The starter needs days, the levain needs hours, and
          the shaped loaf wants a slow, cold overnight proof before it ever sees the oven.
        </p>
        <p>
          Rushing any of those steps shows up in the crumb. This post exists so the embeddable
          comment widget below has somewhere realistic to live.
        </p>
      </article>
      <CommentSection />
    </main>
  )
}
