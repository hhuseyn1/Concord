import { useQuery } from '@tanstack/react-query'
import { FileText } from 'lucide-react'
import { useRef } from 'react'
import { useTranslation } from 'react-i18next'
import { getAttachmentLink } from '../../api/filesService'
import { toast } from '../../components/ui/Toast'

const IMAGE_EXTENSIONS = ['png', 'jpg', 'jpeg', 'webp', 'gif']
const VIDEO_EXTENSIONS = ['mp4']
const AUDIO_EXTENSIONS = ['mp3', 'ogg']

const LINK_REUSE_MS = 9 * 60 * 1000

function getFilename(url) {
  return url.split('/').pop() || 'attachment'
}

function getExtension(url) {
  const filename = getFilename(url.split('?')[0])
  const dot = filename.lastIndexOf('.')
  return dot >= 0 ? filename.slice(dot + 1).toLowerCase() : ''
}

function isGone(error) {
  return error?.status === 404 || error?.status === 403
}

function FileChip({ filename, note, ...props }) {
  const Element = props.onClick ? 'button' : 'div'
  return (
    <Element
      {...(props.onClick ? { type: 'button' } : {})}
      className="mt-1.5 inline-flex items-center gap-2 rounded-md border border-border-default bg-surface-sidebar px-3 py-2 text-sm text-fg-default transition-colors duration-150 enabled:hover:bg-fg-default/5"
      {...props}
    >
      <FileText className="size-4 shrink-0 text-fg-muted" aria-hidden="true" />
      <span className="max-w-64 truncate">{note ?? filename}</span>
    </Element>
  )
}

export function MessageAttachment({ messageId, url }) {
  if (!url) return null
  return <Attachment key={url} messageId={messageId} url={url} />
}

function Attachment({ messageId, url }) {
  const { t } = useTranslation()
  const resumeAtRef = useRef(0)
  const extension = getExtension(url)
  const filename = getFilename(url)
  const isImage = IMAGE_EXTENSIONS.includes(extension)
  const isVideo = VIDEO_EXTENSIONS.includes(extension)
  const isAudio = AUDIO_EXTENSIONS.includes(extension)

  // Links expire, so they are reused only while they are still valid.
  const { data, error, refetch } = useQuery({
    queryKey: ['attachment-link', messageId],
    queryFn: () => getAttachmentLink(messageId),
    enabled: isImage || isVideo || isAudio,
    staleTime: LINK_REUSE_MS,
    gcTime: LINK_REUSE_MS,
    retry: (count, failure) => !isGone(failure) && count < 1,
  })

  async function open() {
    // Opened before the request, because browsers block windows that open later.
    const tab = window.open('', '_blank')
    if (tab) tab.opener = null
    try {
      const link = await getAttachmentLink(messageId)
      if (tab) tab.location.replace(link.url)
      else window.location.assign(link.url)
    } catch (failure) {
      tab?.close()
      toast({ variant: 'danger', title: t(isGone(failure) ? 'messages.attachmentUnavailable' : 'messages.attachmentOpenFailed') })
    }
  }

  function handleMediaError(event) {
    if (Date.now() < data.expiresAt) return
    resumeAtRef.current = event.currentTarget.currentTime ?? 0
    refetch()
  }

  function handleLoadedMetadata(event) {
    if (!resumeAtRef.current) return
    event.currentTarget.currentTime = resumeAtRef.current
    resumeAtRef.current = 0
  }

  if (isGone(error)) return <FileChip note={t('messages.attachmentUnavailable')} />

  if (!data) return <FileChip filename={filename} onClick={open} />

  if (isImage) {
    return (
      <button
        type="button"
        onClick={open}
        className="mt-1.5 block max-w-sm overflow-hidden rounded-md border border-border-default"
      >
        <img
          src={data.url}
          alt={filename}
          className="max-h-80 w-full object-cover"
          loading="lazy"
          onError={handleMediaError}
        />
      </button>
    )
  }

  if (isVideo) {
    return (
      <video
        src={data.url}
        controls
        onError={handleMediaError}
        onLoadedMetadata={handleLoadedMetadata}
        className="mt-1.5 max-h-80 max-w-sm rounded-md border border-border-default"
      />
    )
  }

  return (
    <audio
      src={data.url}
      controls
      onError={handleMediaError}
      onLoadedMetadata={handleLoadedMetadata}
      className="mt-1.5 w-full max-w-sm"
    />
  )
}
