import * as ep from 'element-plus'

// Parent plugins also register their children, such as ElTableColumn and ElFormItem.
export default ep.makeInstaller([
  ep.ElAlert, ep.ElAvatar, ep.ElBadge, ep.ElButton, ep.ElCard, ep.ElCheckbox,
  ep.ElDatePicker, ep.ElDescriptions, ep.ElDialog, ep.ElDivider, ep.ElDrawer,
  ep.ElForm, ep.ElIcon, ep.ElInput, ep.ElInputNumber, ep.ElLink, ep.ElMenu,
  ep.ElPagination, ep.ElPopover, ep.ElResult, ep.ElSelect, ep.ElSkeleton,
  ep.ElSwitch, ep.ElTable, ep.ElTabs, ep.ElTag,
  ep.ElLoading, ep.ElMessage, ep.ElMessageBox,
])
