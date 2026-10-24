// Run in the local Jenkins Script Console. Keeps the Pipeline sandbox enabled.
import jenkins.model.Jenkins
import org.jenkinsci.plugins.workflow.job.WorkflowJob
import org.jenkinsci.plugins.workflow.cps.CpsFlowDefinition
import org.jenkinsci.plugins.pipeline.modeldefinition.parser.Converter

def source = new File('/Users/daisei/EnvTest/Jenkinsfile.ios')
assert source.isFile()
def pipelineText = source.getText('UTF-8')
assert Converter.scriptToPipelineDef(pipelineText) != null
def controller = Jenkins.get()
def name = 'DreamRoom-iOS-AppStore'
def job = controller.getItemByFullName(name)
assert job == null || job instanceof WorkflowJob
if (job != null) assert !job.isBuilding() && !job.isInQueue()
if (job == null) job = controller.createProject(WorkflowJob, name)
job.setDefinition(new CpsFlowDefinition(pipelineText, true))
job.setDescription('DreamRoom iOS 构建、签名、验证与 App Store Connect 上传。默认从 /Users/daisei/EnvTest 已保存源码创建独立快照，全部 Addressables 随包本地部署。App ID 6826454064，Bundle ID com.hotaru.albumdream；构建号默认 Jenkins BUILD_NUMBER。源定义：/Users/daisei/EnvTest/Jenkinsfile.ios。上传不提交审核或上架。')
job.save()
println('CONFIGURED: ' + controller.getRootUrl() + job.getUrl())
println('Pipeline syntax validated; Groovy sandbox enabled; existing build numbers preserved.')
