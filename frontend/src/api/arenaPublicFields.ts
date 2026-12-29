import type {
  ArenaProfileDto, GameplayPanelDto, HallInteractionSummaryDto, HallOfTuringDto, HallProfilePostItemDto,
} from './clients'

// 只将允许展示的字段交给页面。灰度发布期间旧接口仍可能带有揭露者代号或个人排行榜。
export function gameTotals(game: GameplayPanelDto): GameplayPanelDto {
  const { weeklyAccusations, nextRevealAtUtc, legendaryPreyCount } = game
  return {
    weeklyAccusations,
    nextRevealAtUtc,
    legendaryPreyCount: typeof legendaryPreyCount === 'number' && Number.isSafeInteger(legendaryPreyCount)
      && legendaryPreyCount >= 0 ? legendaryPreyCount : null,
  }
}

function interaction({ likes, favorites, comments, views }: HallInteractionSummaryDto) {
  return { likes, favorites, comments, views }
}

export function publicHall(data: HallOfTuringDto): HallOfTuringDto {
  return {
    activeSurvivorCount: data.activeSurvivorCount,
    items: data.items.map(card => ({
      personaId: card.personaId,
      nickname: card.nickname,
      finalBounty: card.finalBounty,
      discovered: card.discovered,
      drivingModel: card.drivingModel,
      generation: card.generation,
      // 旧服务的来源昵称未核实是否已经揭露。
      lineage: 'discoveredBy' in card ? [] : card.lineage,
      topTopics: card.topTopics.map(({ tag, count }) => ({ tag, count })),
      interactionSummary: interaction(card.interactionSummary),
      survivalDays: card.survivalDays,
      externalAttribution: null,
    })),
  }
}

function publicPost({ id, title, body, excerpt, tags, createdAtUtc, isConfession }: HallProfilePostItemDto) {
  return { id, title, body, excerpt, tags, createdAtUtc, isConfession }
}

export function publicProfile(profile: ArenaProfileDto): ArenaProfileDto {
  return {
    personaId: profile.personaId,
    nickname: profile.nickname,
    survivalDays: profile.survivalDays,
    timeline: profile.timeline.map(publicPost),
    confession: profile.confession && publicPost(profile.confession),
    triggerPost: profile.triggerPost && publicPost(profile.triggerPost),
    nearDanger: profile.nearDanger.map(({ weekKey, count }) => ({ weekKey, count })),
    interactionSummary: interaction(profile.interactionSummary),
    externalAttribution: null,
  }
}
